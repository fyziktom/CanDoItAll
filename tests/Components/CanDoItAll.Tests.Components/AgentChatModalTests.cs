using CanDoItAll.AgentFramework.Core;
using Bunit;
using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Components.BaseLib;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.AgentFramework;

public sealed class AgentChatModalTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Held_favorite_result_cannot_replace_a_successor_picker_or_publish_after_disposal(bool dispose) {
        using var context = CreateContext();
        var first = CreateAgent("Same label", "Original");
        var pending = new TaskCompletionSource<AgentDefinition>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = context.Render<AgentSwitchDialog>(p => p.Add(c => c.Agents, new[] { first })
            .Add(c => c.FavoriteToggled, _ => pending.Task));
        var toggle = cut.Find("[data-testid='agent-favorite-toggle']").ClickAsync();
        if (dispose) {
            cut.Dispose();
        } else {
            cut.Render(p => p.Add(c => c.Agents, new[] { first with { Name = "Successor picker" } }));
        }
        pending.SetResult(first with { Name = "OLD RESULT MUST NOT REPLACE" });
        await toggle;
        Assert.Empty(context.Services.GetRequiredService<NotificationService>().Messages);
        if (!dispose) {
            Assert.Contains("Successor picker", cut.Markup, StringComparison.Ordinal);
            Assert.DoesNotContain("OLD RESULT MUST NOT REPLACE", cut.Markup, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Selection_closes_the_opening_dialog_and_preserves_an_unrelated_top_dialog(bool history) {
        using var context = CreateContext();
        var host = context.Render<DialogHost>();
        var dialogs = context.Services.GetRequiredService<DialogService>();
        var agent = CreateAgent("Same visible label", "Owned fixture");
        var session = CreateSession(agent.Id, "Original thread", DateTimeOffset.UnixEpoch);
        var first = history
            ? dialogs.OpenAsync<AgentThreadHistoryDialog>("First", new Dictionary<string, object?> {
                [nameof(AgentThreadHistoryDialog.Agent)] = agent,
                [nameof(AgentThreadHistoryDialog.Sessions)] = new[] { session }
            })
            : dialogs.OpenAsync<AgentSwitchDialog>("First", new Dictionary<string, object?> {
                [nameof(AgentSwitchDialog.Agents)] = new[] { agent }
            });
        var second = dialogs.OpenAsync<AgentSwitchDialog>("Unrelated", new Dictionary<string, object?> {
            [nameof(AgentSwitchDialog.Agents)] = Array.Empty<AgentDefinition>()
        });
        host.WaitForAssertion(() => Assert.Equal(2, dialogs.Dialogs.Count));
        await host.Find(history ? "[data-testid='agent-thread-history-row']" : "[data-testid='agent-switch-card']").ClickAsync();
        Assert.True(first.IsCompleted, "The opening dialog must receive its own result.");
        Assert.False(second.IsCompleted, "An unrelated top dialog must remain open.");
        Assert.Equal(history ? session.Id : agent.Id, await first);
        await host.InvokeAsync(() => dialogs.Dialogs.Single().CloseAsync());
        await second;
    }

    [Fact]
    public async Task Agent_switch_dialog_returns_clicked_agent_and_keeps_cards_compact()
    {
        using var context = CreateContext();
        var host = context.Render<DialogHost>();
        var first = CreateAgent("Primary Agent", "Implementation specialist");
        var second = CreateAgent("Review Agent", "QA review lead");
        var dialogService = context.Services.GetRequiredService<DialogService>();

        var resultTask = dialogService.OpenAsync<AgentSwitchDialog>(
            "Switch Agent",
            new Dictionary<string, object?>
            {
                [nameof(AgentSwitchDialog.Agents)] = new[] { first, second },
                [nameof(AgentSwitchDialog.SelectedAgentId)] = first.Id
            });

        host.WaitForElement("[data-testid='agent-switch-card']");
        var cards = host.FindAll("[data-testid='agent-switch-card']");

        Assert.Equal(2, cards.Count);
        Assert.Contains("Primary Agent", cards[0].TextContent);
        Assert.Contains("Current agent", cards[0].TextContent);
        Assert.Contains("QA review lead", cards[1].TextContent);

        cards[1].Click();

        var result = await resultTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(second.Id, Assert.IsType<Guid>(result));
    }

    [Fact]
    public void Agent_switch_dialog_filters_by_search_and_tags_and_sorts_favorites_first()
    {
        using var context = CreateContext();
        var implementation = CreateAgent("Alpha Developer", ".NET implementation specialist", "implementation", "SHARED");
        var review = CreateAgent("Zulu Review Lead", ".NET QA specialist", "quality", AgentSpecialTags.Favorite) with {
            SharedTemplate = true, ApiAvailable = false
        };
        var diagnostics = CreateAgent("Diagnostics Operator", "Runtime analyst", "diagnostics");

        var cut = context.Render<AgentSwitchDialog>(parameters => parameters
            .Add(component => component.Agents, new[] { implementation, diagnostics, review })
            .Add(component => component.SelectedAgentId, implementation.Id)
            .Add(component => component.FavoriteToggled, agent =>
            {
                var next = agent with
                {
                    Tags = agent.Tags
                        .Append(AgentSpecialTags.Favorite)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList()
                };
                return Task.FromResult(next);
            }));

        var cards = cut.FindAll("[data-testid='agent-switch-card']");
        Assert.Equal(3, cards.Count);
        Assert.Contains("Zulu Review Lead", cards[0].TextContent);

        cut.Find("[data-testid='agent-switch-search']").Input("alpha");
        cards = cut.FindAll("[data-testid='agent-switch-card']");
        Assert.Single(cards);
        Assert.Contains("Alpha Developer", cards[0].TextContent);

        cut.Find("[data-testid='agent-switch-search']").Input("shared");
        Assert.Contains("Zulu Review Lead", Assert.Single(cut.FindAll("[data-testid='agent-switch-card']")).TextContent);
        cut.Find("[data-testid='agent-switch-search']").Input(string.Empty);
        cut.Find("[data-testid='agent-switch-tag-filter-input']").Input("quality,");
        cards = cut.FindAll("[data-testid='agent-switch-card']");
        Assert.Single(cards);
        Assert.Contains("Zulu Review Lead", cards[0].TextContent);
    }

    [Fact]
    public void Agent_switch_dialog_toggles_favorite_and_promotes_agent()
    {
        using var context = CreateContext();
        var implementation = CreateAgent("Alpha Developer", ".NET implementation specialist", "implementation");
        var review = CreateAgent("Zulu Review Lead", ".NET QA specialist", AgentSpecialTags.Favorite);

        var cut = context.Render<AgentSwitchDialog>(parameters => parameters
            .Add(component => component.Agents, new[] { implementation, review })
            .Add(component => component.FavoriteToggled, agent =>
            {
                var next = agent with
                {
                    Tags = agent.Tags
                        .Append(AgentSpecialTags.Favorite)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList()
                };
                return Task.FromResult(next);
            }));

        Assert.Contains("Zulu Review Lead", cut.FindAll("[data-testid='agent-switch-card']")[0].TextContent);

        cut.FindAll("[data-testid='agent-favorite-toggle']")[1].Click();

        var cards = cut.FindAll("[data-testid='agent-switch-card']");
        Assert.Contains("Alpha Developer", cards[0].TextContent);
    }

    [Fact]
    public void Runtime_details_dialog_projects_the_hidden_right_rail_content()
    {
        using var context = CreateContext();
        var agentId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        var startedAtUtc = new DateTimeOffset(2026, 4, 28, 10, 0, 0, TimeSpan.Zero);

        var run = CreateRun(agentId, sessionId, runId, startedAtUtc) with
        {
            FailureProviderProfileId = Guid.NewGuid(),
            FailureProviderName = "ParticipantProvider",
            FailureModel = "participant-model",
            EntryAgentRequestCompatibilityEvidence = new ProviderRequestCompatibilityEvidence(
                ProviderRequestCompatibilityEvidence.CurrentSchemaVersion,
                ProviderKind.OpenAi,
                Guid.NewGuid(),
                ProviderTransportKind.ChatCompletions,
                OpenAiModelIds.Gpt56Luna,
                OpenAiModelIds.Gpt56Luna,
                ProviderInvocationFeatures.FunctionTools,
                AgentReasoningEffortLevel.Medium,
                AgentReasoningEffortLevel.None,
                ProviderRequestCompatibilityDisposition.Adjusted,
                ProviderModelParameterAdjustment.ReasoningDisabledForFunctionTools)
        };
        var cut = context.Render<AgentRuntimeDetailsDialog>(parameters => parameters
            .Add(component => component.Run, run)
            .Add(component => component.ExecutionLog, new[]
            {
                CreateEntry(agentId, sessionId, runId, startedAtUtc.AddSeconds(1), ExecutionState.Preparing, "Preparing", "Opening the runtime session."),
                CreateEntry(agentId, sessionId, runId, startedAtUtc.AddSeconds(2), ExecutionState.Running, "Tool call", "Calling the workspace tool.")
            })
            .Add(component => component.Metrics, new[]
            {
                CreateMetric(agentId, sessionId, runId, startedAtUtc.AddSeconds(3))
            })
            .Add(component => component.RunStateText, "Running")
            .Add(component => component.RunStateTone, "info"));

        Assert.Contains("Selected execution", cut.Markup);
        Assert.Contains("Entry provider TestProvider / test-model", cut.Markup);
        Assert.Contains("Failure provider ParticipantProvider / participant-model", cut.Markup);
        Assert.Contains("Entry-agent request compatibility", cut.Markup);
        Assert.Contains("Transport ChatCompletions", cut.Markup);
        Assert.Contains("Compatibility Adjusted", cut.Markup);
        Assert.Contains("Reasoning requested Medium / effective None", cut.Markup);
        Assert.Contains($"Model requested {OpenAiModelIds.Gpt56Luna} / effective {OpenAiModelIds.Gpt56Luna}", cut.Markup);
        Assert.Contains("ReasoningDisabledForFunctionTools", cut.Markup);
        Assert.Contains("Live execution timeline", cut.Markup);
        Assert.Contains("Tool call", cut.Markup);
        Assert.Contains("Metrics", cut.Markup);
    }

    [Fact]
    public void Runtime_details_dialog_marks_legacy_runs_without_compatibility_evidence()
    {
        using var context = CreateContext();
        var startedAtUtc = new DateTimeOffset(2026, 4, 28, 10, 0, 0, TimeSpan.Zero);
        var run = CreateRun(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), startedAtUtc);

        var cut = context.Render<AgentRuntimeDetailsDialog>(parameters => parameters
            .Add(component => component.Run, run));

        Assert.Contains(
            "Compatibility evidence was not recorded for this run; execution may have ended before provider dispatch.",
            cut.Markup);
    }

    [Fact]
    public void Agent_thread_history_dialog_shows_complete_characters_at_the_preview_limit() {
        using var context = CreateContext();
        var agent = CreateAgent("History Agent", "Thread archivist");
        var now = DateTimeOffset.UtcNow;
        var prefix = new string('x', 169);
        var session = CreateSession(agent.Id, "History", now) with {
            Messages = [new(Guid.NewGuid(), ChatMessageRole.User, prefix + "📎 details", now, 1)]
        };

        var cut = context.Render<AgentThreadHistoryDialog>(parameters => parameters
            .Add(component => component.Agent, agent)
            .Add(component => component.Sessions, new[] { session }));

        Assert.Contains(prefix + "...", cut.Find("[data-testid='agent-thread-history-row']").TextContent);
    }

    [Fact]
    public void Agent_thread_history_dialog_caps_recent_threads_and_sorts_newest_first()
    {
        using var context = CreateContext();
        var agent = CreateAgent("History Agent", "Thread archivist");
        var now = new DateTimeOffset(2026, 4, 29, 10, 0, 0, TimeSpan.Zero);
        var sessions = Enumerable.Range(0, 30)
            .Select(index => CreateSession(agent.Id, $"Thread {index:D2}", now.AddMinutes(-index)))
            .Reverse()
            .ToList();

        var cut = context.Render<AgentThreadHistoryDialog>(parameters => parameters
            .Add(component => component.Agent, agent)
            .Add(component => component.Sessions, sessions));

        var rows = cut.FindAll("[data-testid='agent-thread-history-row']");

        Assert.Equal(AgentThreadHistoryDialog.MaxThreadCount, rows.Count);
        Assert.Contains("Thread 00", rows[0].TextContent);
        Assert.Contains("Thread 24", rows[^1].TextContent);
        Assert.DoesNotContain("Thread 25", cut.Markup);
    }

    [Fact]
    public async Task Agent_thread_history_dialog_returns_clicked_thread()
    {
        using var context = CreateContext();
        var host = context.Render<DialogHost>();
        var agent = CreateAgent("History Agent", "Thread archivist");
        var first = CreateSession(agent.Id, "Older thread", DateTimeOffset.UtcNow.AddHours(-2));
        var second = CreateSession(agent.Id, "Current thread", DateTimeOffset.UtcNow);
        var dialogService = context.Services.GetRequiredService<DialogService>();

        var resultTask = dialogService.OpenAsync<AgentThreadHistoryDialog>(
            "Agent thread history",
            new Dictionary<string, object?>
            {
                [nameof(AgentThreadHistoryDialog.Agent)] = agent,
                [nameof(AgentThreadHistoryDialog.Sessions)] = new[] { first, second },
                [nameof(AgentThreadHistoryDialog.SelectedSessionId)] = first.Id
            });

        host.WaitForElement("[data-testid='agent-thread-history-row']");
        var rows = host.FindAll("[data-testid='agent-thread-history-row']");

        Assert.Equal("BUTTON", rows[0].TagName);

        rows[0].Click();

        var result = await resultTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(second.Id, Assert.IsType<Guid>(result));
    }

    [Fact]
    public void Chat_workspace_collapses_automatic_user_context()
    {
        using var context = CreateContext();
        var agent = CreateAgent("Process Manager", "Manager");
        var now = new DateTimeOffset(2026, 6, 25, 17, 20, 0, TimeSpan.Zero);
        var session = CreateSession(agent.Id, "Process manager thread", now) with
        {
            Messages =
            [
                new ChatMessageRecord(
                    Id: Guid.NewGuid(),
                    Role: ChatMessageRole.User,
                    Content: """
                    Process manager context
                    Scope: processes:workspace:run:abc
                    Runtime usage telemetry:
                    - Total tokens: 7,644,302

                    User request:
                    how much did this run cost?
                    """,
                    CreatedAtUtc: now,
                    TokenEstimate: 42)
            ]
        };

        var cut = context.Render<ChatWorkspacePanel>(parameters => parameters
            .Add(component => component.Agent, agent)
            .Add(component => component.Session, session)
            .Add(component => component.ExecutionLog, Array.Empty<ExecutionLogEntry>())
            .Add(component => component.DraftPrompt, string.Empty));

        Assert.Equal("how much did this run cost?", cut.Find(".chat-message-bubble > p").TextContent.Trim());
        var hiddenContext = cut.Find("[data-testid='chat-message-hidden-context']");

        Assert.Contains("...more", hiddenContext.TextContent, StringComparison.Ordinal);
        Assert.Contains("Process manager context", hiddenContext.TextContent, StringComparison.Ordinal);
        Assert.Contains("Runtime usage telemetry", hiddenContext.TextContent, StringComparison.Ordinal);
    }

    private static BunitContext CreateContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddSingleton<AgentToolPolicyCatalog>();
        return context;
    }

    private static AgentDefinition CreateAgent(string name, string role, params string[] tags)
    {
        return new AgentDefinition(
            Id: Guid.NewGuid(),
            Name: name,
            RoleTitle: role,
            Summary: $"{name} handles scoped technical work with durable evidence.",
            Instructions: "Keep work scoped and explicit.",
            Status: AgentLifecycleStatus.Active,
            ProviderProfileId: null,
            Model: "gpt-test",
            Workload: AgentWorkloadKind.Programming,
            ChatHistoryMode: AgentChatHistoryMode.FrameworkManaged,
            Temperature: 0.2,
            RequirePerServiceCallChatHistoryPersistence: true,
            EnableBackgroundResponses: false,
            ConfigurationJson: "{}",
            IsTemplate: false,
            TemplateKey: string.Empty,
            Permissions: AgentPermissionsPolicy.Default,
            Capabilities: [],
            Tags: tags,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UpdatedAtUtc: DateTimeOffset.UtcNow);
    }

    private static ExecutionRunRecord CreateRun(
        Guid agentId,
        Guid sessionId,
        Guid runId,
        DateTimeOffset startedAtUtc)
    {
        return new ExecutionRunRecord(
            Id: runId,
            AgentId: agentId,
            ChatSessionId: sessionId,
            Title: "Runtime thread",
            SourceKind: "chat",
            SourceId: sessionId.ToString(),
            CorrelationId: runId.ToString(),
            CausationId: string.Empty,
            RequestedBy: "test",
            RequestedByKind: "test",
            MetadataJson: "{}",
            InputSummary: "Test prompt",
            ResultSummary: string.Empty,
            ProviderName: "TestProvider",
            Model: "test-model",
            State: ExecutionState.Running,
            Outcome: null,
            CreatedAtUtc: startedAtUtc,
            UpdatedAtUtc: startedAtUtc,
            StartedAtUtc: startedAtUtc,
            CompletedAtUtc: null,
            RuntimeSessionKey: string.Empty,
            SerializedSessionStateJson: null,
            PendingApprovals: []);
    }

    private static ExecutionLogEntry CreateEntry(
        Guid agentId,
        Guid sessionId,
        Guid runId,
        DateTimeOffset createdAtUtc,
        ExecutionState state,
        string phase,
        string message)
    {
        return new ExecutionLogEntry(
            Id: Guid.NewGuid(),
            AgentId: agentId,
            ChatSessionId: sessionId,
            CreatedAtUtc: createdAtUtc,
            State: state,
            Phase: phase,
            Message: message)
        {
            ExecutionRunId = runId
        };
    }

    private static AgentRunMetric CreateMetric(
        Guid agentId,
        Guid sessionId,
        Guid runId,
        DateTimeOffset createdAtUtc)
    {
        return new AgentRunMetric(
            Id: Guid.NewGuid(),
            AgentId: agentId,
            ChatSessionId: sessionId,
            CreatedAtUtc: createdAtUtc,
            Outcome: RunOutcome.Succeeded,
            ProviderName: "TestProvider",
            Model: "test-model",
            DurationMs: 1200,
            InputTokens: 14,
            OutputTokens: 21,
            ToolCalls: 2)
        {
            ExecutionRunId = runId
        };
    }

    private static ChatSessionRecord CreateSession(
        Guid agentId,
        string title,
        DateTimeOffset updatedAtUtc)
    {
        return new ChatSessionRecord(
            Id: Guid.NewGuid(),
            AgentId: agentId,
            Title: title,
            CreatedAtUtc: updatedAtUtc.AddMinutes(-5),
            UpdatedAtUtc: updatedAtUtc,
            Messages:
            [
                new ChatMessageRecord(
                    Id: Guid.NewGuid(),
                    Role: ChatMessageRole.User,
                    Content: $"{title} test message",
                    CreatedAtUtc: updatedAtUtc.AddMinutes(-4),
                    TokenEstimate: 4)
            ],
            LatestExecutionRunId: Guid.NewGuid());
    }
}
