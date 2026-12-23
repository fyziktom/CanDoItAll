using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using Xunit.Abstractions;
using static CanDoItAll.Tests.Integration.Api.ApiUserSessionIntegrationTests;

namespace CanDoItAll.Tests.Integration.Api;

[Trait("Category", "HostPlatform")]
[Trait("Category", "LiveProcess")]
public sealed class DecisionMultiQuestionLiveTests(ITestOutputHelper output) {
    private const string Gate = "CANDOITALL_RUN_MULTI_QUESTION_QUALIFICATION";
    private const string Structured = "CANDOITALL_LIVE_STRUCTURED_DECISION_MODEL";

    private enum Topic { Shipping, Billing, Access }
    private sealed record Ticket(string Input, bool Call, Topic Topic, int Severity);
    private sealed record Prediction(Ticket Ticket, double Probability, Topic Topic, double Score);

    private static readonly DecisionQuestion[] Questions = [
        new("call", "Does the customer explicitly request a phone call?"),
        new("topic", "Which team handles this ticket?", DecisionQuestionKind.Choice, [
            new(nameof(Topic.Shipping), "Parcel delivery or shipping"),
            new(nameof(Topic.Billing), "Invoices and charges"),
            new(nameof(Topic.Access), "Login or account access")
        ]),
        new("severity", "Rate the impact on work, using only the information provided.", DecisionQuestionKind.Score, [
            new("routine", "Routine inquiry, no disruption"),
            new("delayed", "Work is delayed but continues"),
            new("stopped", "Work is completely blocked")
        ])
    ];

    private static readonly Ticket[] Tickets = [
        new("Prosím zavolejte mi. Nikdo se nepřihlásí a práce celého týmu stojí.", true, Topic.Access, 2),
        new("Where will the parcel be delivered next week? Please reply by email.", false, Topic.Shipping, 0),
        new("Dvojí fakturace nás zdržela, ale pracujeme dál. Vyřešme to písemně.", false, Topic.Billing, 1),
        new("Could you phone me about setting up a new account for next month?", true, Topic.Access, 0),
        new("The parts haven't arrived, so production is at a complete stop. Call me.", true, Topic.Shipping, 2),
        new("Jak na faktuře poznám datum splatnosti? Stačí zpráva.", false, Topic.Billing, 0),
        new("Login takes ten minutes. We can still work, just more slowly. No calls please.", false, Topic.Access, 1),
        new("Zásilka má zpoždění, ale práce pokračuje. Ozvěte se mi telefonicky.", true, Topic.Shipping, 1),
        new("All work is blocked by a disputed invoice. Please email an update.", false, Topic.Billing, 2),
        new("Kvůli přístupu do účtu pracuji pomaleji, zvládnu to. Zavolejte mi.", true, Topic.Access, 1),
        new("How is the monthly fee calculated? Please give me a call.", true, Topic.Billing, 0),
        new("Balík chybí, provoz se úplně zastavil. Nevolejte, budu na chatu.", false, Topic.Shipping, 2)
    ];

    [LiveQualificationFact(DecisionTestProvider.OllamaModel, Gate)]
    public Task Ollama_returns_native_distributions() => ExerciseAsync(DecisionTestProvider.OllamaModel, DecisionProtocol.Ollama);

    [LiveQualificationFact(DecisionTestProvider.OpenAiModel, Gate)]
    public Task OpenAI_returns_native_distributions() => ExerciseAsync(DecisionTestProvider.OpenAiModel, DecisionProtocol.OpenAI);

    [LiveQualificationFact(Structured, Gate)]
    public Task StructuredChat_reports_ratings_without_distributions() => ExerciseAsync(Structured, DecisionProtocol.StructuredChat);

    private async Task ExerciseAsync(string variable, DecisionProtocol protocol) {
        await using var host = await CreateHostAsync(Password(), useInMemoryDatabase: false);
        var target = await PromptQualificationLiveTests.ConfigureAsync(host, variable, protocol);
        var native = protocol != DecisionProtocol.StructuredChat;
        var count = native ? Tickets.Length : 4;
        var predictions = new List<Prediction>();
        var operations = new HashSet<Guid>();
        for (var index = 0; index < count; index++) {
            var ticket = Tickets[index];
            var questions = Questions.Skip(index % 3).Concat(Questions.Take(index % 3)).ToArray();
            var start = Stopwatch.GetTimestamp();
            using var response = await host.Client.PostAsJsonAsync("/api/decisions", new {
                Target = target, ticket.Input, Questions = questions, AllowExternal = protocol != DecisionProtocol.Ollama
            });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = (await response.Content.ReadFromJsonAsync<DecisionResult>())!;
            var elapsed = Stopwatch.GetElapsedTime(start);
            Assert.Equal(target, result.Target);
            Assert.NotEqual(Guid.Empty, result.OperationId);
            Assert.True(operations.Add(result.OperationId));
            Assert.Equal(questions.Select(q => (q.Id, q.Kind)), result.Answers.Select(a => (a.Id, a.Kind)));
            var call = result.Answers.Single(a => a.Kind == DecisionQuestionKind.Predicate);
            var choice = result.Answers.Single(a => a.Kind == DecisionQuestionKind.Choice);
            var severity = result.Answers.Single(a => a.Kind == DecisionQuestionKind.Score);
            var probability = call.Probability!.Value;
            var score = severity.Score!.Value;
            Assert.InRange(probability, 0d, 1d);
            Assert.InRange(score, 0d, 2d);
            Assert.Null(call.Distribution);
            var topic = Enum.Parse<Topic>(choice.Choice!);
            Assert.Equal(topic.ToString(), choice.Choice);
            if (native) {
                var topics = Distribution(choice);
                Assert.True(topics[(int)topic] >= topics.Max() - 1e-6);
                var levels = Distribution(severity);
                Assert.InRange(Math.Abs(score - levels[1] - 2 * levels[2]), 0d, 0.002);
            } else {
                Assert.Null(choice.Distribution);
                Assert.Null(severity.Distribution);
            }
            predictions.Add(new(ticket, probability, topic, score));
            output.WriteLine("Q03 " + JsonSerializer.Serialize(new {
                Index = index, Model = target.Model, Protocol = protocol.ToString(), result.OperationId,
                Milliseconds = elapsed.TotalMilliseconds, result.Usage, Estimate = result.Cost, result.Currency,
                Probability = probability, Topic = topic.ToString(), Score = score
            }));
        }
        var topicsById = Enum.GetValues<Topic>();
        var matrix = topicsById.Select(actual => topicsById.Select(predicted =>
            predictions.Count(p => p.Ticket.Topic == actual && p.Topic == predicted)).ToArray()).ToArray();
        var f1 = topicsById.Average(topic => {
            var expected = predictions.Count(p => p.Ticket.Topic == topic);
            var selected = predictions.Count(p => p.Topic == topic);
            return 2d * matrix[(int)topic][(int)topic] / (expected + selected);
        });
        output.WriteLine("Q03 " + JsonSerializer.Serialize(new {
            Protocol = protocol.ToString(), Count = count,
            TopicOrder = Enum.GetNames<Topic>(), ChoiceMatrix = matrix, MacroF1 = f1,
            ScoreMae = predictions.Average(p => Math.Abs(p.Ticket.Severity - p.Score)),
            Brier = predictions.Average(p => Math.Pow((p.Ticket.Call ? 1 : 0) - p.Probability, 2)),
            Predicate = new[] { false, true }.Select(value => new {
                Expected = value, Count = predictions.Count(p => p.Ticket.Call == value),
                Correct = predictions.Count(p => p.Ticket.Call == value && (p.Probability >= 0.5) == value)
            })
        }));
    }

    private static IReadOnlyList<double> Distribution(DecisionAnswer answer) {
        var values = answer.Distribution!;
        Assert.Equal(3, values.Count);
        Assert.All(values, value => Assert.InRange(value, 0d, 1d));
        Assert.InRange(Math.Abs(1d - values.Sum()), 0d, 0.002);
        return values;
    }
}
