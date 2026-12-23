using CanDoItAll.AgentFramework.Maf;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.ProviderHistory.Persistence;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration;

[Trait("Category", "HostPlatform")]
public sealed class SharedProviderDecisionDispatchTests {
    [Fact]
    public async Task Denied_local_probe_returns_the_entire_reservation_but_a_handed_off_decision_keeps_it() {
        const string endpoint = "http://127.0.0.1:11434";
        const string model = "decision-fixture";
        var binding = new DecisionModelBinding(model, DecisionProtocol.Ollama, endpoint, LocalOnly: true);
        var provider = new ProviderProfile(Guid.NewGuid(), "Probe", ProviderKind.Ollama, endpoint, "", model,
            ProviderTransportKind.ChatCompletions, true, false, false, false, false,
            DecisionModelPolicy.Write("{}", [binding]), "", "", null, [model]) {
            ModelPrices = [new(model, 1, 1, 3)]
        };
        var budget = Guid.NewGuid();
        var resource = Guid.NewGuid();
        await using var environment = CanDoItAllTestEnvironment.Create("shared-decision-probe");
        await using var application = await TestApplication.CreateAsync(new TestHarnessOptions {
            TestEnvironment = environment,
            ActiveProfile = environment.CreatePostgreSqlProfile("primary"),
            ConfigurationOverrides = new Dictionary<string, string?> {
                ["ProviderDispatch:Shared"] = "true",
                ["ProviderDispatch:Resources:0:Id"] = resource.ToString(),
                ["ProviderDispatch:Resources:0:ProviderIds:0"] = provider.Id.ToString(),
                ["ProviderDispatch:Resources:0:Capacity"] = "1",
                ["ProviderDispatch:Resources:0:MaximumBillableTokens"] = "1000",
                ["ProviderDispatch:Resources:0:Budget:Id"] = budget.ToString(),
                ["ProviderDispatch:Resources:0:Budget:Currency"] = "USD",
                ["ProviderDispatch:Resources:0:Budget:Limit"] = "0.008"
            }
        });
        var reservations = application.Services.GetRequiredService<SharedProviderDispatchReservations>();
        using var transport = new DecisionTransportStub();
        using var client = new HttpClient(transport, disposeHandler: false);
        var history = new ControlledHistory(application.Services.GetRequiredService<IProviderHistoryRecorder>());
        var registry = new HistoryProviderDriverFactory(
            new AgentProviderDriverRegistry([new OllamaProviderDriver(client, localDecisionClient: client)]),
            history, TimeProvider.System);
        var driver = registry.Resolve<IProviderDecisionDriver>(provider.Kind);
        var gate = new ProviderDispatchLaneGate(registry, reservations);
        await using var runtime = new ProviderRuntimeHandle(ProviderRuntimeDescriptor.FromProfile(provider), registry, gate);
        await using var db = await application.Services.GetRequiredService<IDbContextFactory<ProviderHistoryDbContext>>().CreateDbContextAsync();
        var query = new ProviderDispatchQuery(provider, AgentProviderCapabilityKind.Decision, AgentProviderOperationKind.Decide, model);
        var actor = new ManagedCredentialId(Guid.NewGuid());
        var request = new ProviderDecisionRequest(provider, new(provider.Id, model, DecisionProtocol.Ollama),
            "Green.", [new("green", "Is it green?")], null, [],
            HistoryInvocationContext.Create(caller: new(HistoryAuthenticationKind.ManagedCredential, actor)));
        var transfer = Guid.Empty;
        var rejected = 0;

        using var cancellation = new CancellationTokenSource();
        history.BeforeStart = async token => {
            Assert.Equal(.004m, (await reservations.ReadBudgetAsync(budget, token)).Reserved);
            await cancellation.CancelAsync();
            token.ThrowIfCancellationRequested();
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DispatchAsync(request, cancellation.Token));
        await AssertReleaseAsync(ProviderChargeState.NotSent, 0m);
        Assert.Empty(transport.Requests);

        history.BeforeStart = _ => Task.FromException(new IOException("History unavailable."));
        await Assert.ThrowsAsync<IOException>(() => DispatchAsync(request));
        await AssertReleaseAsync(ProviderChargeState.NotSent, 0m);
        Assert.Empty(transport.Requests);
        history.BeforeStart = null;

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => DispatchAsync(request with {
            AuthorizeProbeAsync = _ => {
                rejected++;
                return ValueTask.FromException(new UnauthorizedAccessException());
            }
        }));
        await AssertReleaseAsync(ProviderChargeState.NotSent, 0m);
        Assert.Equal(1, rejected);
        Assert.Empty(transport.Requests);

        await Assert.ThrowsAsync<TimeoutException>(() => DispatchAsync(request));
        await AssertReleaseAsync(ProviderChargeState.Uncertain, .004m);
        Assert.Equal(["/api/show", "/v1/systemone"], transport.Requests);

        transport.WithheldResponse = true;
        var attemptHistory = HistoryInvocationContext.Create(caller: new(HistoryAuthenticationKind.ManagedCredential, actor));
        var refusal = await Assert.ThrowsAsync<ProviderDecisionResponseException>(() =>
            DispatchAsync(request with { History = attemptHistory }));
        Assert.True(refusal.Refused);
        await AssertReleaseAsync(ProviderChargeState.Settled, .004m, .000025m);
        Assert.Equal(["/api/show", "/v1/systemone", "/api/show", "/v1/systemone"], transport.Requests);
        var evidence = Assert.Single(attemptHistory.Attempts.EvidenceSnapshot());
        Assert.Equal(HistoryOutcome.Failed, evidence.Outcome);
        Assert.Equal(.000025m, evidence.Price.Amount);

        Task<ProviderDecisionResult> DispatchAsync(ProviderDecisionRequest payload, CancellationToken caller = default) =>
            runtime.DispatchAsync(new ProviderRuntimeDispatchRequest<ProviderDecisionRequest>(query, payload), (context, token) => {
                transfer = context.TransferId.Value;
                return driver.DecideAsync(context.Payload, token);
            }, caller);

        async Task AssertReleaseAsync(ProviderChargeState state, decimal reserved, decimal spent = 0m) {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (gate.GetSnapshot().Active > 0) {
                await Task.Delay(10, timeout.Token);
            }
            Assert.Empty(await reservations.ReadActiveAsync(resource, timeout.Token));
            var stored = await db.Database.SqlQuery<int>($"""
                SELECT "State" AS "Value" FROM "ProviderHistory_DispatchTransfers" WHERE "Id" = {transfer}
                """).SingleAsync(timeout.Token);
            Assert.Equal((int)state, stored);
            Assert.Equal(new ProviderBudgetBalance(spent, reserved, .008m - reserved - spent, false, "USD"),
                await reservations.ReadBudgetAsync(budget, timeout.Token));
        }
    }

    private sealed class ControlledHistory(IProviderHistoryRecorder inner) : IProviderHistoryRecorder {
        public Func<CancellationToken, Task>? BeforeStart { get; set; }

        public async Task<HistoryAttemptStart> BeginAsync(HistoryInvocation invocation, CancellationToken cancellationToken) {
            if (BeforeStart is { } before) {
                await before(cancellationToken);
            }
            return await inner.BeginAsync(invocation, cancellationToken);
        }

        public Task CompleteAsync(HistoryAttemptStart start, HistoryAttemptCompletion completion, string? response,
            CancellationToken cancellationToken) => inner.CompleteAsync(start, completion, response, cancellationToken);
    }

    private sealed class DecisionTransportStub : HttpMessageHandler {
        public List<string> Requests { get; } = [];
        public bool WithheldResponse { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add(path);
            if (path == "/api/show") {
                return Task.FromResult(new HttpResponseMessage {
                    Content = new StringContent("""{"capabilities":["decision"]}""")
                });
            }
            if (!WithheldResponse) {
                throw new TimeoutException("No decision response.");
            }
            return Task.FromResult(new HttpResponseMessage {
                Content = new StringContent("""
                    {"answers":{"green":{"type":"refusal"}},"usage":{"input_tokens":10,"output_tokens":5}}
                    """)
            });
        }
    }
}
