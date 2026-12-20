using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Runtime.Abstractions;

namespace CanDoItAll.AgentFramework.Core;

internal sealed partial class AgentFrameworkWorkspaceExecutionService
{
    public async Task<IReadOnlyList<ChatSessionRecord>> ListChatSessionsAsync(
        Guid agentId,
        CancellationToken cancellationToken = default)
    {
        if (store is ISandboxWorkspaceChatQueryStore chatQueryStore)
        {
            var summaries = await chatQueryStore.ListChatSessionSummariesAsync(agentId, cancellationToken);
            var sessions = new List<ChatSessionRecord>(summaries.Count);
            foreach (var summary in summaries)
            {
                if (await chatQueryStore.GetChatSessionAsync(summary.Id, cancellationToken) is { } session &&
                    session.AgentId == agentId)
                {
                    sessions.Add(session);
                }
            }

            return sessions
                .OrderByDescending(item => item.UpdatedAtUtc)
                .ToList();
        }

        var executionState = await store.LoadExecutionAsync(cancellationToken);
        return executionState.ChatSessions
            .Where(item => item.AgentId == agentId)
            .OrderByDescending(item => item.UpdatedAtUtc)
            .ToList();
    }

    public async Task<ChatSessionRecord> GetOrCreateChatSessionAsync(
        Guid agentId,
        Guid? chatSessionId = null,
        CancellationToken cancellationToken = default,
        string? initialTitle = null)
    {
        if (chatSessionId is not null && initialTitle is not null) {
            throw new ArgumentException("An initial title applies only to a new chat session.", nameof(initialTitle));
        }
        var title = initialTitle is null ? "New exploration thread" : ChatSessionTitleChange.Normalize(initialTitle);
        if (chatSessionId.HasValue)
        {
            if (store is ISandboxWorkspaceChatQueryStore chatQueryStore)
            {
                var catalog = await store.LoadCatalogAsync(cancellationToken);
                EnsureAgentExists(catalog, agentId);
                return EnsureAgentOwnsSession(
                    await chatQueryStore.GetChatSessionAsync(chatSessionId.Value, cancellationToken),
                    agentId,
                    chatSessionId.Value);
            }

            var document = await store.LoadAsync(cancellationToken);
            EnsureAgentExists(document.ToCatalog(), agentId);
            return EnsureAgentOwnsSession(document.ToExecutionState(), agentId, chatSessionId.Value);
        }

        if (store is ISandboxWorkspaceChatSessionStore chatSessionStore)
        {
            var catalog = await store.LoadCatalogAsync(cancellationToken);
            EnsureAgentExists(catalog, agentId);
            var now = executionClock.GetUtcNow();
            return await chatSessionStore.CreateChatSessionAsync(
                new ChatSessionRecord(
                    Id: Guid.NewGuid(),
                    AgentId: agentId,
                    Title: title,
                    CreatedAtUtc: now,
                    UpdatedAtUtc: now,
                    RuntimeSessionKey: string.Empty,
                    SerializedSessionStateJson: null,
                    Messages: [],
                    PendingApprovals: []),
                cancellationToken);
        }

        ChatSessionRecord? createdSession = null;
        await store.UpdateWorkspaceAsync(document =>
        {
            var catalog = document.ToCatalog();
            var executionState = document.ToExecutionState();
            EnsureAgentExists(catalog, agentId);

            createdSession = new ChatSessionRecord(
                Id: Guid.NewGuid(),
                AgentId: agentId,
                Title: title,
                CreatedAtUtc: executionClock.GetUtcNow(),
                UpdatedAtUtc: executionClock.GetUtcNow(),
                RuntimeSessionKey: string.Empty,
                SerializedSessionStateJson: null,
                Messages: [],
                PendingApprovals: []);

            return SandboxWorkspaceDocument.Combine(
                catalog,
                executionState with
                {
                    ChatSessions = ReplaceChatSession(executionState.ChatSessions, createdSession)
                });
        }, cancellationToken);

        return createdSession ?? throw new InvalidOperationException("Chat session could not be created.");
    }

    public async Task<ChatSessionRecord> RenameChatSessionAsync(
        Guid agentId,
        Guid chatSessionId,
        string title,
        string expectedTitle,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedTitle);
        var change = new ChatSessionTitleChange(agentId, chatSessionId, expectedTitle,
            ChatSessionTitleChange.Normalize(title), executionClock.GetUtcNow());
        if (store is ISandboxWorkspaceChatSessionStore chatSessionStore) {
            return await chatSessionStore.RenameChatSessionAsync(change, cancellationToken);
        }

        ChatSessionRecord? renamedSession = null;
        await store.UpdateWorkspaceAsync(document =>
        {
            var catalog = document.ToCatalog();
            var executionState = document.ToExecutionState();
            EnsureAgentExists(catalog, agentId);

            var session = EnsureAgentOwnsSession(executionState, agentId, chatSessionId);
            renamedSession = change.Apply(session);

            return SandboxWorkspaceDocument.Combine(
                catalog,
                executionState with
                {
                    ChatSessions = ReplaceChatSession(executionState.ChatSessions, renamedSession)
                });
        }, cancellationToken);

        return renamedSession ?? throw new InvalidOperationException("Chat session could not be renamed.");
    }

    public Task<AgentChatRunResult> SendMessageWithinOperationAsync(
        IAgentExecutionActivityOperationLease operation,
        Guid agentId,
        Guid? chatSessionId,
        string prompt,
        AgentChatRunOptions options,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? attachmentPaths = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidateActivityOperation(
            operation,
            agentId,
            chatSessionId,
            options.InitialActivityOperationId);
        return ExecuteWithinActivityBoundaryAsync(
            operation,
            () => SendMessageCoreEntryAsync(
                operation,
                agentId,
                chatSessionId,
                prompt,
                options,
                cancellationToken,
                attachmentPaths));
    }

    private async Task<AgentChatRunResult> SendMessageCoreEntryAsync(
        IAgentExecutionActivityOperationLease activityOperation,
        Guid agentId,
        Guid? chatSessionId,
        string prompt,
        AgentChatRunOptions options,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? attachmentPaths)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            throw new InvalidOperationException("Prompt is required.");
        }

        ArgumentNullException.ThrowIfNull(options);
        EnsureRequiredActivityOperationId(
            options.InitialActivityOperationId,
            nameof(options));
        var defaultContext = new ExecutionInvocationContext(
            SourceKind: "chat-session",
            SourceId: chatSessionId?.ToString("N") ?? string.Empty,
            CorrelationId: string.Empty,
            CausationId: string.Empty,
            RequestedBy: "sandbox-chat",
            RequestedByKind: "interactive",
            MetadataJson: "{}");
        var requestedContext = options.Context ?? defaultContext;
        var invocationContext = requestedContext with
        {
            MetadataJson = BuildChatMetadataJson(options, requestedContext.MetadataJson)
        };
        var request = new ExecutionRunRequest(
            AgentId: agentId,
            Prompt: prompt.Trim(),
            InitialActivityOperationId: options.InitialActivityOperationId,
            ChatSessionId: chatSessionId,
            Context: invocationContext,
            AutoApprovePendingToolCalls: false,
            InputAttachmentPaths: attachmentPaths)
        {
            TransientContext = options.TransientContext,
            PlanningOwner = options.PlanningOwner
        };
        var result = await ExecuteRunEntryAsync(
            activityOperation,
            request,
            cancellationToken,
            persistTranscript: true);

        return new AgentChatRunResult(
            ChatSessionId: result.ChatSessionId ?? throw new InvalidOperationException("Chat-backed execution runs must return a chat session id."),
            AssistantMessage: result.AssistantMessage ?? throw new InvalidOperationException("Chat-backed execution runs must produce an assistant message."),
            Metric: result.Metric ?? throw new InvalidOperationException("Provider-backed chat requires its actual run metric."))
        {
            ExecutionRunId = result.ExecutionRunId,
            State = result.State,
            ContextCompletionNotification = result.ContextCompletionNotification
        };
    }

    private static string BuildChatMetadataJson(AgentChatRunOptions? options, string? baseMetadataJson)
    {
        var metadataJson = string.IsNullOrWhiteSpace(baseMetadataJson) ? "{}" : baseMetadataJson;
        if (options?.RuntimeToolProvidersEnabled == false)
        {
            metadataJson = ExecutionInvocationMetadata.ApplyRuntimeToolProvidersEnabled(metadataJson, enabled: false);
        }

        if (options?.WorkspaceToolsEnabled == false)
        {
            metadataJson = ExecutionInvocationMetadata.ApplyWorkspaceToolsEnabled(metadataJson, enabled: false);
        }

        if (options?.ToolCapabilitiesEnabled == false)
        {
            metadataJson = ExecutionInvocationMetadata.ApplyToolCapabilitiesEnabled(metadataJson, enabled: false);
        }

        return metadataJson;
    }

    public Task<AgentChatRunResult> RespondToPendingApprovalsWithinOperationAsync(
        IAgentExecutionActivityOperationLease operation,
        Guid agentId,
        Guid chatSessionId,
        IReadOnlyList<PendingToolApprovalDecision> decisions,
        bool autoApprovePendingToolCalls = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        ValidateActivityOperation(
            operation,
            agentId,
            chatSessionId,
            operation.StreamId.OperationId);
        return ExecuteWithinActivityBoundaryAsync(
            operation,
            () => RespondToPendingApprovalsCoreAsync(
                operation,
                agentId,
                chatSessionId,
                operation.StreamId.OperationId,
                decisions,
                autoApprovePendingToolCalls,
                cancellationToken));
    }

    private async Task<AgentChatRunResult> RespondToPendingApprovalsCoreAsync(
        IAgentExecutionActivityOperationLease activityOperation,
        Guid agentId,
        Guid chatSessionId,
        AgentExecutionOperationId activityOperationId,
        IReadOnlyList<PendingToolApprovalDecision> decisions,
        bool autoApprovePendingToolCalls,
        CancellationToken cancellationToken)
    {
        var executionRunId = await ResolveOrCreatePendingExecutionRunIdAsync(agentId, chatSessionId, cancellationToken);
        var result = await ContinueExecutionRunEntryAsync(
            activityOperation,
            executionRunId,
            activityOperationId,
            decisions,
            autoApprovePendingToolCalls,
            cancellationToken);

        return ToAgentChatRunResult(result, chatSessionId);
    }

    internal static AgentChatRunResult ToAgentChatRunResult(ExecutionRunResult result, Guid chatSessionId) {
        if (result.EffectContinuation is { } continuation) {
            if (continuation.ChatSessionId != chatSessionId) {
                throw new InvalidOperationException("Receipt continuation cannot change the original chat.");
            }
            return AgentChatRunResult.ForEffectContinuation(continuation);
        }
        return new AgentChatRunResult(
            ChatSessionId: result.ChatSessionId ?? chatSessionId,
            AssistantMessage: result.AssistantMessage ?? throw new InvalidOperationException("Chat-backed approval continuations must produce an assistant message."),
            Metric: result.Metric ?? throw new InvalidOperationException("Provider-backed chat requires its actual run metric."))
        {
            ExecutionRunId = result.ExecutionRunId,
            State = result.State,
            ContextCompletionNotification = result.ContextCompletionNotification
        };
    }

    public async Task<IReadOnlyList<ExecutionLogEntry>> ListExecutionLogAsync(
        Guid agentId,
        Guid? chatSessionId = null,
        CancellationToken cancellationToken = default)
    {
        var executionState = await store.LoadExecutionAsync(cancellationToken);
        return executionState.ExecutionLog
            .Where(item => item.AgentId == agentId && (!chatSessionId.HasValue || item.ChatSessionId == chatSessionId.Value))
            .OrderByDescending(item => item.CreatedAtUtc)
            .ToList();
    }

    public async Task<IReadOnlyList<AgentRunMetric>> ListMetricsAsync(
        Guid agentId,
        CancellationToken cancellationToken = default)
    {
        var executionState = await store.LoadExecutionAsync(cancellationToken);
        return executionState.Metrics
            .Where(item => item.AgentId == agentId)
            .OrderByDescending(item => item.CreatedAtUtc)
            .ToList();
    }

    private async Task<(ChatSessionRecord Session, AgentRuntimeResponse Response, int TotalInputTokens, int TotalCachedInputTokens, int TotalOutputTokens, int TotalToolCalls)> ContinueAutoApprovedRunAsync(
        ExecutionRunRecord run,
        AgentExecutionOperationId activityOperationId,
        AgentDefinition agent,
        ProviderProfile provider,
        ChatSessionRecord session,
        Guid? chatSessionId,
        IReadOnlyList<CapabilityCatalogItem> attachedCapabilities,
        IReadOnlyList<AgentMemoryRecord> memory,
        AgentRuntimeResponse initialResponse,
        Func<ExecutionState, string, string, Task> progressCallback,
        AgentStructuredOutputContract? structuredOutput,
        AgentRuntimeHandoffExecutionOptions? handoffOptions,
        IReadOnlySet<string> resolvedApprovalRequestIds,
        Action<AgentRuntimeResponse> responseObserved,
        CancellationToken cancellationToken)
    {
        var currentSession = session;
        var currentResponse = initialResponse;
        var totalInputTokens = initialResponse.InputTokens;
        var totalCachedInputTokens = initialResponse.CachedInputTokens;
        var totalOutputTokens = initialResponse.OutputTokens;
        var totalToolCalls = initialResponse.ToolCalls;
        var resolvedApprovalIds = resolvedApprovalRequestIds.ToHashSet(StringComparer.Ordinal);

        while (currentResponse.PendingApprovals.Count > 0 && ShouldAutoApprovePendingToolCalls(agent, currentSession))
        {
            // The initial run snapshot predates the first checkpoint written by the runtime.
            if (run.ToolAdmission is { Support: AgentToolAdmissionSupport.Recoverable, Segments.Length: > 0 } ||
                currentResponse.PendingApprovals.Any(approval => approval.ToolAdmission is not null)) {
                var admittedRun = await TryPersistAutomaticAdmissionDecisionAsync(run.Id, currentResponse.PendingApprovals, cancellationToken);
                if (admittedRun is null) {
                    break;
                }

                run = admittedRun;
            }

            foreach (var pendingApproval in currentResponse.PendingApprovals)
            {
                resolvedApprovalIds.Add(pendingApproval.ApprovalId);
            }

            await AppendExecutionLogAsync(
                run.Id,
                agent.Id,
                chatSessionId,
                ExecutionState.WaitingOnTool,
                "Approval policy",
                $"{ResolveApprovalPolicySource(agent, currentSession)} auto-approved {currentResponse.PendingApprovals.Count} pending tool request(s).",
                cancellationToken);

            currentSession = currentSession with
            {
                UpdatedAtUtc = executionClock.GetUtcNow(),
                Compatibility = ChatSessionRuntimeCompatibilityAdapter.CreateCompatibility(
                    currentResponse.RuntimeSessionKey,
                    currentResponse.SerializedSessionStateJson,
                    currentResponse.PendingApprovals,
                    ChatSessionRuntimeCompatibilityAdapter.AutoApprovePendingToolCalls(currentSession))
            };

            await progressCallback(
                ExecutionState.Preparing,
                "Auto approval continuation",
                "Preparing the automatically approved tool continuation.");
            var continuationResponse = await continuationRuntime.ContinueAsync(
                new AgentRuntimeContinuationRequest(
                    agent,
                    provider,
                    currentSession,
                    attachedCapabilities,
                    memory,
                    Decisions: currentResponse.PendingApprovals
                        .Select(item => new AgentRuntimeApprovalDecision(item.ApprovalId, Approved: true))
                        .ToArray(),
                    string.IsNullOrWhiteSpace(ChatSessionRuntimeCompatibilityAdapter.RuntimeSessionKeyOrEmpty(currentSession))
                        ? null
                        : ChatSessionRuntimeCompatibilityAdapter.RuntimeSessionKeyOrEmpty(currentSession),
                    progressCallback,
                    SuppressApprovalRequirements: false,
                    StructuredOutput: structuredOutput,
                    ExecutionOptions: CreateRuntimeExecutionOptionsCore(
                        run,
                        activityOperationId,
                        structuredOutput,
                        handoffOptions,
                        inputAttachments: null,
                        jsonSchemaOutput: null))
                {
                    ResolvedApprovalRequestIds = resolvedApprovalIds.ToHashSet(StringComparer.Ordinal)
                },
                cancellationToken);

            currentResponse = continuationResponse with {
                UsageObservations = [
                    .. ProviderUsageHistory.Attach(currentResponse.UsageObservations, currentResponse.HistoryEvidence),
                    .. ProviderUsageHistory.Attach(continuationResponse.UsageObservations, continuationResponse.HistoryEvidence)
                ],
                ToolInvocationTraces = AggregateToolInvocationTraces(
                    currentResponse.ToolInvocationTraces,
                    continuationResponse.ToolInvocationTraces)
            };
            responseObserved(currentResponse);

            totalInputTokens += currentResponse.InputTokens;
            totalCachedInputTokens += currentResponse.CachedInputTokens;
            totalOutputTokens += currentResponse.OutputTokens;
            totalToolCalls += currentResponse.ToolCalls;
        }

        return (currentSession, currentResponse, totalInputTokens, totalCachedInputTokens, totalOutputTokens, totalToolCalls);
    }

    private async Task<ExecutionRunRecord?> TryPersistAutomaticAdmissionDecisionAsync(Guid runId,
        IReadOnlyList<PendingToolApprovalRecord> expected, CancellationToken cancellationToken) {
        var mutations = TryGetExecutionRunMutationStore()
            ?? throw new InvalidOperationException("Durable auto-approval requires the canonical current-state run writer.");
        var approved = false;
        var detail = await mutations.UpdateExecutionRunDetailAsync(runId, current => {
            var journal = current.Run.ToolAdmission
                ?? throw new InvalidOperationException("The admitted run lost its tool journal.");
            if (!current.Run.PendingApprovals.SequenceEqual(expected)) {
                throw new AgentToolAdmissionException("tool-admission.stale-approval", "Auto-approval no longer matches the saved pending batch.");
            }

            if (expected.Any(approval => AgentToolJournalTransitions.RequireProposal(journal,
                    approval.ToolAdmission ?? throw new InvalidOperationException("The saved approval has no intent binding."))
                    .Payload.Effect == AgentToolProposalEffect.SensitiveDisclosure)) {
                return current;
            }

            var decisions = expected.Select(approval => new PendingToolApprovalDecision(approval.ApprovalId, true) {
                ToolAdmission = approval.ToolAdmission
            }).ToArray();
            var now = executionClock.GetUtcNow();
            var audit = ExecutionRunStateTransitions.ApplyApprovalDecision(current.Approvals, current.Run,
                decisions, now, "auto-approval", runId.ToString("N"), toolPolicies);
            var run = ExecutionRunStateTransitions.CreateContinuationStartRun(current.Run, true, true, now) with {
                ToolAdmission = AgentToolJournalTransitions.ApplyDecisions(journal, expected, decisions, automatic: true)
            };
            approved = true;
            return current with { Run = run, Approvals = audit.RunApprovals };
        }, cancellationToken);
        return approved ? detail.Run : null;
    }

    private static IReadOnlySet<string> ResolveDecidedApprovalRequestIds(
        IReadOnlyList<ExecutionApprovalRecord> approvals)
    {
        return approvals
            .Where(approval => approval.Status != ExecutionApprovalStatus.Pending)
            .Select(approval => approval.ApprovalId)
            .ToHashSet(StringComparer.Ordinal);
    }

    internal static IReadOnlyList<AgentToolInvocationTrace> AggregateToolInvocationTraces(
        IReadOnlyList<AgentToolInvocationTrace> accumulatedTraces,
        IReadOnlyList<AgentToolInvocationTrace> continuationTraces)
    {
        ArgumentNullException.ThrowIfNull(accumulatedTraces);
        ArgumentNullException.ThrowIfNull(continuationTraces);

        if (accumulatedTraces.Count == 0 && continuationTraces.Count == 0)
        {
            return [];
        }

        var aggregatedTraces = new List<AgentToolInvocationTrace>(
            accumulatedTraces.Count + continuationTraces.Count);
        AppendRebased(accumulatedTraces);
        AppendRebased(continuationTraces);
        return aggregatedTraces;

        void AppendRebased(IReadOnlyList<AgentToolInvocationTrace> traces)
        {
            foreach (var trace in traces
                         .OrderBy(item => item.Sequence)
                         .ThenBy(item => item.StartedAtUtc))
            {
                aggregatedTraces.Add(trace with
                {
                    Sequence = aggregatedTraces.Count + 1
                });
            }
        }
    }

    private static bool ShouldAutoApprovePendingToolCalls(AgentDefinition agent, ChatSessionRecord session)
        => agent.Permissions.AutoApproveExternalCallsByDefault || ChatSessionRuntimeCompatibilityAdapter.AutoApprovePendingToolCalls(session);

    private void ValidateActivityOperation(
        IAgentExecutionActivityOperationLease operation,
        Guid agentId,
        Guid? chatSessionId,
        AgentExecutionOperationId operationId)
    {
        ValidateActivityOperationScope(operation);
        if (agentId == Guid.Empty ||
            operation.AgentId != agentId)
        {
            throw new InvalidOperationException(
                "The activity operation belongs to a different agent.");
        }

        if (operationId.Value == Guid.Empty ||
            operation.StreamId.OperationId != operationId)
        {
            throw new InvalidOperationException(
                "The activity operation id does not match the chat request.");
        }

        if (chatSessionId.HasValue &&
            operation.ChatSessionId != chatSessionId)
        {
            throw new InvalidOperationException(
                "The activity operation belongs to a different chat session.");
        }
    }

    private void ValidateActivityOperationScope(
        IAgentExecutionActivityOperationLease operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (operation.StreamId.DatabaseProfileId !=
            activityWorkspaceIdentity.DatabaseProfileId)
        {
            throw new InvalidOperationException(
                "The activity operation belongs to a different database profile.");
        }

        if (operation.StreamId.WorkspaceScope !=
            activityWorkspaceIdentity.WorkspaceScope)
        {
            throw new InvalidOperationException(
                "The activity operation belongs to a different workspace scope.");
        }
    }

    private static string ResolveApprovalPolicySource(AgentDefinition agent, ChatSessionRecord session)
    {
        if (ChatSessionRuntimeCompatibilityAdapter.AutoApprovePendingToolCalls(session))
        {
            return "Run auto-approve";
        }

        return agent.Permissions.AutoApproveExternalCallsByDefault
            ? "Agent default auto-approve"
            : "Manual approval";
    }

    private static IReadOnlyList<CapabilityCatalogItem> ResolveAttachedCapabilities(
        SandboxWorkspaceCatalog catalog,
        AgentDefinition agent)
    {
        var attachedCapabilityIds = agent.Capabilities.Select(item => item.CapabilityId).ToHashSet();
        return catalog.Capabilities
            .Where(item => attachedCapabilityIds.Contains(item.Id))
            .Where(item => !AgentCapabilityRequirementEvaluator.IsRetiredCapability(item))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<AgentMemoryRecord> ResolveAgentMemory(
        SandboxWorkspaceCatalog catalog,
        Guid agentId)
    {
        return catalog.Memory
            .Where(item => item.AgentId == agentId)
            .OrderByDescending(item => item.Importance)
            .ThenByDescending(item => item.CreatedAtUtc)
            .ToList();
    }

    private IReadOnlyList<AgentMemoryRecord> ResolveAgentMemoryForRun(
        SandboxWorkspaceCatalog catalog,
        Guid agentId,
        ExecutionRunRecord run)
    {
        return IsGovernedMachineCriticalRun(run)
            ? []
            : ResolveAgentMemory(catalog, agentId);
    }
}
