using System.Text.Json;
using System.Text.RegularExpressions;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Builder;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Core;
using CanDoItAll.Processes.Drivers.Abstractions;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

[Trait("Category", "Playwright")]
[Trait("Category", "HostPlatform")]
public sealed class ProcessRecoveryBrowserTests {
    [Theory]
    [InlineData(ProcessDiagnosticRetrySafety.SafeToRetry)]
    [InlineData(ProcessDiagnosticRetrySafety.UnsafeToRetry)]
    public async Task Managed_artifact_conflict_retries_once_only_when_safe_and_keeps_the_result_after_reload(ProcessDiagnosticRetrySafety safety) {
        var strategy = new ConflictStrategy(safety);
        await using var wire = await AgentResponseFixture.StartAsync("unused");
        var managerInput = string.Empty;
        wire.HoldReply = false;
        wire.Steps = [input => {
            managerInput = input.GetProperty("input").EnumerateArray()
                .SelectMany(item => item.GetProperty("content").EnumerateArray())
                .Select(part => part.GetProperty("text").GetString()!)
                .Single(text => text.Contains("<application_context_json>", StringComparison.Ordinal));
            return new([], "Review completed.");
        }];
        await using var host = await ProcessNativeBrowserHost.StartAsync(wire.BaseUrl, cancellationRecovery: true,
            configureServices: services => {
                services.AddSingleton<IProcessRuntimeStrategyFactoryResolver>(strategy);
                services.AddSingleton<IProcessExecutionObservationReader>(strategy);
                services.AddSingleton<IProcessRuntimeUsageTelemetryReader>(strategy);
            },
            managedArtifacts: true, recordRuns: true);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1600, Height = 960 } });
        await page.GotoAsync(host.BaseUrl + "/processes");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await Assertions.Expect(page.GetByTestId("processes-page-scaffold")).ToHaveAttributeAsync("data-interactive", "true", new() { Timeout = 30_000 });
        await page.GetByTestId("processes-catalog-definitions").ClickAsync();
        await page.GetByTestId("processes-definition-" + ProcessNativeBrowserHost.CompleteDefinition).ClickAsync();
        await page.GetByTestId("processes-tab-definitions").ClickAsync();
        await Assertions.Expect(page.GetByTestId("processes-definition-editor-name")).ToHaveValueAsync(ProcessNativeBrowserHost.CompleteDefinition);
        await page.GetByTestId("processes-command-launchrun").ClickAsync();
        await page.WaitForURLAsync(new Regex("[?&]runId="), new() { Timeout = 90_000 });
        var runId = new ProcessRunId(Guid.Parse(QueryHelpers.ParseQuery(new Uri(page.Url).Query)["runId"].ToString()));
        var safe = safety == ProcessDiagnosticRetrySafety.SafeToRetry;
        var expected = safe ? ProcessRuntimeStatus.Completed : ProcessRuntimeStatus.Blocked;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var state = await ReadStateAsync();
        while (state.Status != expected && !deadline.IsCancellationRequested) {
            await Task.Delay(200);
            state = await ReadStateAsync();
        }
        Assert.True(state.Status == expected,
            $"Run {runId} remained {state.Status}, expected {expected}. Calls {strategy.Calls}, receipts {state.AppliedResults.Count}, automatic actions {state.BlockedRecoveryActions.Count}");
        var decision = Assert.IsType<ProcessRecoveryDecisionReceipt>(state.AppliedResults.First().RecoveryDecision);
        Assert.Equal(ProcessRecoveryDecisionKind.ManagerRequired, decision.DecisionKind);
        Assert.Equal(ProcessRecoveryRouteKind.ManagerAction, decision.RouteKind);
        if (safe) {
            var action = Assert.Single(state.BlockedRecoveryActions);
            Assert.Equal(state.AppliedResults.First().IdempotencyKey, action.SourceResultIdempotencyKey);
            Assert.Equal(ProcessRuntimeBlockedRecoveryPhase.CurrentStep, action.Phase);
            Assert.Equal(action.SourceBlockedStepInstanceId, action.TargetStepInstanceId);
        } else {
            Assert.Empty(state.BlockedRecoveryActions);
        }
        await page.ReloadAsync();
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await page.WaitForFunctionAsync("() => typeof databaseSwitchListeners !== 'undefined' && databaseSwitchListeners.size === 1");
        var status = safe ? ProcessProjectedRunStatus.Completed : ProcessProjectedRunStatus.NeedsAttention;
        await page.GetByTestId("live-processes-refresh-button").ClickAsync();
        var card = page.GetByTestId("live-processes-run-card");
        await Assertions.Expect(card).ToContainTextAsync(status.ToString(), new() { Timeout = 30_000 });
        if (safe) {
            await Assertions.Expect(card).Not.ToContainTextAsync(ProcessRuntimeProjectionEventTypeNames.ProcessRunBlocked);
        }
        await page.GetByTestId("live-processes-run-open-details").First.ClickAsync();
        await Assertions.Expect(page.GetByTestId("live-processes-run-detail-dialog")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        var detail = page.GetByTestId("live-processes-run-detail-dialog-content");
        await Assertions.Expect(detail.GetByText(status.ToString(), new() { Exact = true }).First).ToBeVisibleAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex($"[?&]runId={runId.Value:D}(&|$)", RegexOptions.IgnoreCase));
        await Assertions.Expect(detail.GetByTestId("live-processes-dialog-request-rework")).ToHaveCountAsync(safe ? 0 : 1);
        await page.ScreenshotAsync(new() { Path = Path.Combine(host.Evidence, $"recovery-{safety}.png") });
        var reloaded = await ReadStateAsync();
        Assert.Equal(expected, reloaded.Status);
        Assert.Equal(safe ? 2 : 1, strategy.Calls);
        Assert.Equal(strategy.Calls, reloaded.AppliedResults.Count);
        Assert.Equal(state.BlockedRecoveryActions.Count, reloaded.BlockedRecoveryActions.Count);

        if (safe) {
            using var recording = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            ProcessRunRecord? record;
            do {
                await Task.Delay(250, recording.Token);
                record = await host.ReadAsync(services => services.GetRequiredService<IProcessRunRecordStore>().GetAsync(runId));
            } while (record?.Summary.FactsStatus != ProcessRunFactsStatus.Completed);
            Assert.Equal(0.037m, record.Summary.Metrics.ActualCost);
            Assert.Equal(300, record.Summary.Metrics.TotalTokenCount);
            Assert.Equal(2, Assert.Single(record.Facts!.Steps).AttemptCount);
            await page.GotoAsync($"{host.BaseUrl}/processes?runId={runId.Value:D}&definitionKey={ProcessNativeBrowserHost.CompleteDefinition}");
            await Assertions.Expect(page.GetByTestId("processes-page-scaffold")).ToHaveAttributeAsync("data-interactive", "true");
            await page.GetByTestId("processes-detail-tab-manager-chat").ClickAsync();
            var manager = page.GetByTestId("processes-manager-chat-agent-select");
            await Assertions.Expect(manager).ToBeEnabledAsync(new() { Timeout = 30_000 });
            if (await manager.InputValueAsync() != host.AgentId.ToString("D")) {
                await manager.SelectOptionAsync(host.AgentId.ToString("D"));
            }
            var chat = page.GetByTestId("processes-manager-chat-tab");
            var question = chat.GetByTestId("chat-prompt-input");
            await question.FillAsync("How much did the selected run cost including its retry? Show the attempts.");
            await question.PressAsync("Tab");
            await chat.GetByTestId("chat-send-button").ClickAsync();
            await Assertions.Expect(chat.GetByTestId("agent-execution-activity-phase")).ToHaveTextAsync("Completed", new() { Timeout = 60_000 });
            await page.ScreenshotAsync(new() { Path = Path.Combine(host.Evidence, "recovery-cost.png") });
            using var context = JsonDocument.Parse(managerInput[(managerInput.IndexOf('{'))..(managerInput.LastIndexOf('}') + 1)]);
            var runtime = context.RootElement.GetProperty("fragments").EnumerateArray()
                .Select(fragment => fragment.GetProperty("content").GetString()!)
                .Single(text => text.Contains("selectedRunFacts", StringComparison.Ordinal));
            using var snapshot = JsonDocument.Parse(runtime);
            var facts = snapshot.RootElement.GetProperty("selectedRunFacts");
            var step = Assert.Single(facts.GetProperty("steps").EnumerateArray());
            Assert.Equal(2, step.GetProperty("attemptCount").GetInt32());
            Assert.Equal(0.037m, step.GetProperty("actualCostUsd").GetDecimal());
            Assert.Equal(300, step.GetProperty("totalTokens").GetInt64());
        }

        async Task<ProcessRuntimeStateSnapshot> ReadStateAsync() => (await host.ReadAsync(services =>
            services.GetRequiredService<IProcessRuntimeStateStore>().LoadAsync(runId)))!;
    }

    private sealed class ConflictStrategy(ProcessDiagnosticRetrySafety safety) : IProcessRuntimeStrategyFactoryResolver, IProcessStrategy,
        IProcessExecutionObservationReader, IProcessRuntimeUsageTelemetryReader {
        private readonly System.Collections.Concurrent.ConcurrentQueue<ProcessExecutionObservation> executions = new();
        private readonly System.Collections.Concurrent.ConcurrentQueue<ProcessRuntimeUsageObservation> usage = new();
        private readonly Guid worker = Guid.NewGuid();

        public ValueTask<IReadOnlyList<ProcessRuntimeUsageObservation>> ListAsync(ProcessRuntimeUsageTelemetryQuery query,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ProcessRuntimeUsageObservation>>([..usage.Where(row => query.RunIds.Contains(row.RunId))]);

        public async ValueTask<ProcessRuntimeUsageTelemetryReadResult> ReadAsync(ProcessRuntimeUsageTelemetryQuery query,
            CancellationToken cancellationToken = default) => new(await ListAsync(query, cancellationToken), true);

        public ValueTask<IReadOnlyList<ProcessExecutionObservation>> ListAsync(ProcessExecutionObservationQuery query,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ProcessExecutionObservation>>([..executions.Where(row => query.RunIds.Contains(row.RunId) &&
                (query.StepInstanceIds.Count == 0 || query.StepInstanceIds.Contains(row.StepInstanceId)))]);

        public async ValueTask<ProcessExecutionObservationReadResult> ReadAsync(ProcessExecutionObservationQuery query,
            CancellationToken cancellationToken = default) => new(await ListAsync(query, cancellationToken), true);

        private const string Code = "fixture.artifact.version_changed";
        private const string Summary = "A newer version of the inventory report is available.";
        private int calls;
        public int Calls => Volatile.Read(ref calls);

        public ValueTask<IProcessStrategyFactory> ResolveAsync(ProcessStrategyBindingSnapshot binding, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IProcessStrategyFactory>(new Factory(binding, this));

        public ValueTask<StrategyResultEnvelope> ExecuteAsync(ProcessStrategyExecutionContext context, CancellationToken cancellationToken = default) {
            cancellationToken.ThrowIfCancellationRequested();
            var conflict = Interlocked.Increment(ref calls) == 1;
            var summary = conflict ? Summary : "Reconciled the inventory report.";
            var hash = ProcessPlanHasher.ComputeContentHash(summary);
            var execution = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var step = context.StepId!.Value;
            executions.Enqueue(new(execution, context.RunId, step, worker, "Inspector", "Fixture", "test", "Completed", "Succeeded",
                now, now, now, now, "", summary, [], [], [], ""));
            var tokens = conflict ? 100 : 200;
            usage.Enqueue(new(Guid.NewGuid(), execution, context.RunId, step, now, "Fixture", "test", "Response", "Known", true,
                tokens - 20, 0, 20, 0, tokens, 0m, conflict ? 0.012m : 0.025m));
            return ValueTask.FromResult(new StrategyResultEnvelope(
                context.Binding.StrategyId, context.Binding.StrategyVersion, Guid.NewGuid(),
                conflict ? StrategyOutcome.NeedsManager : StrategyOutcome.Succeeded, [], [],
                conflict ? [new(new(Code), StrategyDiagnosticSensitivity.Normal, hash, summary, null, safety,
                    ProcessDiagnosticIdempotencyClassification.Idempotent)] : [],
                conflict ? [new(new(Code), hash, summary)] : [], hash) { UserSafeSummary = summary, ExecutionRunId = new ProcessExecutionRunId(execution) });
        }

        private sealed class Factory(ProcessStrategyBindingSnapshot binding, IProcessStrategy strategy) : IProcessStrategyFactory {
            public ProcessStrategyDescriptor Descriptor { get; } =
                new(binding.StrategyId, binding.StrategyVersion, ProcessStrategyKind.StepExecution, new HashSet<CapabilityTag>()) {
                    RequiredHostCapabilities = binding.HostCapabilities.Select(fact => fact.Id).ToHashSet()
                };

            public ValueTask<IProcessStrategy> CreateAsync(ProcessStrategyBindingSnapshot binding, CancellationToken cancellationToken = default)
                => ValueTask.FromResult(strategy);
        }
    }
}
