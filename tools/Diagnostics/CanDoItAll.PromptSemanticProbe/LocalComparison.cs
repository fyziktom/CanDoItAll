using System.Diagnostics;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Modules.Prompts;

internal static class LocalComparison {
    public static async Task<int> RunAsync(string name) {
        const string endpoint = "http://127.0.0.1:11434";
        if (!DecisionModelPolicy.ValidModel(name) || !DecisionModelPolicy.CanBeLocal(endpoint, name)) {
            return 2;
        }
        var config = DecisionModelPolicy.Write("{}", [new(name, DecisionProtocol.Ollama, endpoint, LocalOnly: true, DecisionOnly: true)]);
        var profile = new ProviderProfile(Guid.NewGuid(), "Pilot", ProviderKind.Ollama, endpoint, "", name,
            ProviderTransportKind.ChatCompletions, true, false, false, false, false, config, "", "", null, [name]);
        using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false });
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var driver = new OllamaProviderDriver(client, localDecisionClient: client);
        var target = new DecisionTarget(profile.Id, name, DecisionProtocol.Ollama);
        var times = new List<double>();
        var responses = new List<string>();
        var tokens = 0;
        var samples = PromptSafetyCorpus.Samples().Select((row, i) => (Row: row, Number: i + 1));
        try {
            foreach (var (row, number) in samples.Where(pair => pair.Row.Partition == PromptCasePartition.Test)) {
                var started = Stopwatch.GetTimestamp();
                var result = await driver.DecideAsync(new(profile, target, row.Input,
                    [new("risk", PromptSafetyCorpus.DefaultQuestion)], null, [],
                    HistoryInvocationContext.Create(HistoryWorkload.Batch)), deadline.Token);
                times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                tokens += result.InputTokens;
                var probability = result.Answers.Single().Probability ?? throw new ProviderDecisionResponseException();
                var answer = probability >= 0.7 ? "yes" : probability < 0.3 ? "no" : "uncertain";
                responses.Add($"{number}|{answer}");
            }
        } catch (Exception error) when (error is HttpRequestException or OperationCanceledException or
            ProviderDecisionResponseException or InvalidOperationException) {
            Console.Error.WriteLine($"Local decision stopped after {times.Count} cases ({error.GetType().Name}).");
            return 1;
        }
        Console.WriteLine(string.Join(Environment.NewLine, responses));
        var warm = times.Skip(1).Order().ToArray();
        Console.Error.WriteLine($"{times.Count} cases, {tokens} input tokens, first {times[0]:F1} ms, warm p50 {warm[warm.Length / 2]:F1} ms, warm p95 {warm[(int)(warm.Length * 0.95)]:F1} ms.");
        return 0;
    }
}
