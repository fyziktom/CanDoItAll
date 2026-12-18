using System.Diagnostics;
using System.Globalization;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.Web.Collaboration;

internal sealed record SharedWorkflowTestReceipt(int CompletedSteps, int TotalSteps, long ElapsedMilliseconds, SharedTurnUsage Usage) {
    internal string Summary(bool cs) {
        var cost = Usage.CostUsd is { } usd
            ? "USD " + usd.ToString("0.00######", CultureInfo.InvariantCulture)
            : cs ? "cena nezjištěna" : "cost unavailable";
        var prefix = cs ? "Zkouška workflow" : "Workflow test";
        var steps = cs ? "dokončené kroky" : "completed steps";
        return $"{prefix} · {steps} {CompletedSteps}/{TotalSteps} · {ElapsedMilliseconds} ms · {Usage.Tokens} tokens · {cost}";
    }
}

internal sealed record SharedTextWorkflow(string Name, string Instructions, SharedWorkflowStep[]? Steps = null) {
    internal LlmCallComponent[]? CreateComponents(AgentDefinition agent, DateTimeOffset now) {
        if (!ValidName(Name) || Steps is not null && (Steps.Length is < 2 or > 5 || Instructions.Length != 0)) {
            return null;
        }
        var sequence = Steps ?? [new(Name, Instructions)];
        if (sequence.Any(step => step is null || !ValidName(step.Name) ||
            string.IsNullOrWhiteSpace(step.Instructions) || step.Instructions.Length > 4000) ||
            sequence.Select(step => step.Name.Trim()).Distinct(StringComparer.Ordinal).Count() != sequence.Length ||
            sequence.Sum(step => step.Instructions.Length) > 8000) {
            return null;
        }
        return sequence.Select(step => new LlmCallComponent(WorkflowComponentId.New(), step.Name.Trim(), agent.ProviderProfileId,
            agent.Model, WorkflowModality.Text, new(null, null, false, ""), step.Instructions.Trim(), WorkflowValueShape.Text,
            WorkflowValueShape.Text, AgentPermissionsPolicy.Default, now, now)).ToArray();

        static bool ValidName(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 200 && !value.Any(char.IsControl);
    }

    internal static async Task<SharedActionReceipt> TryStepsAsync(IReadOnlyList<LlmCallComponent> steps, string input, bool cs,
        Func<CancellationToken, ValueTask> authorize, Func<string, string, CancellationToken, Task<SharedModelReply>> sample,
        CancellationToken token) {
        var started = Stopwatch.GetTimestamp();
        var usage = new SharedTurnUsage(0, 0m);
        var results = new List<string>();
        for (var i = 0; i < steps.Count; i++) {
            var step = steps[i];
            await authorize(token);
            SharedModelReply output;
            try {
                output = await sample(step.Instructions, input, token);
            } catch (SharedProjectAssistant.PromptRejectedException) {
                var failed = cs ? $"Zkouška skončila chybou v kroku {i + 1}. Zkontrolujte využití modelu před opakováním."
                    : $"Test failed at step {i + 1}. Check model usage before retrying.";
                return Finish(failed, false);
            }
            usage = new(usage.Tokens + output.Usage.Tokens, usage.CostUsd + output.Usage.CostUsd);
            await authorize(token);
            results.Add($"**{i + 1}. {step.Name}**\n\n{output.Answer}");
            input = output.Answer;
        }
        var heading = cs ? "Výsledek zkoušky" : "Test result";
        return Finish(heading + "\n\n" + string.Join("\n\n", results), true);

        SharedActionReceipt Finish(string message, bool succeeded) {
            var receipt = new SharedWorkflowTestReceipt(results.Count, steps.Count, Stopwatch.GetElapsedTime(started).Ticks / TimeSpan.TicksPerMillisecond, usage);
            return new($"{message}\n\n{receipt.Summary(cs)}", usage, succeeded, receipt);
        }
    }
}
