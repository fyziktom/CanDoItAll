using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web.Infrastructure;

namespace CanDoItAll.Web.Collaboration;

internal sealed record ConversationWorkflowChoice(Guid Id, Guid VersionId, string Name);

internal sealed class ConversationWorkflowRunner(IConversationAccounts accounts, ConversationReviewOperations reviews,
    IWorkflowCatalogSearchService search, IWorkflowCatalogService catalog, IWorkflowComponentLibraryService components,
    IWorkflowLaunchService launcher, IWorkflowRuntimeManager runtime, IWorkflowArtifactStore artifacts,
    IWorkflowArtifactContentStore content, ILogger<ConversationWorkflowRunner> logger, SharedProjectWebSession? session = null,
    SharedResourceAuthorization? grants = null, SharedWorkflowExecution? shared = null) {
    internal const int MaximumInputCharacters = 8000;

    private sealed record Access(Guid UserId, WorkflowCatalogAudience? Audience) {
        internal bool Allows(Guid id) => Audience is null || Audience.DirectIds.Contains(id);
    }

    private async Task<Access> AccessAsync(ConversationReviewSource source, CancellationToken token) {
        var actor = await reviews.RequireAsync(source, token);
        if (accounts.IsPersonal) {
            return new(actor.UserId, null);
        }
        if (session is null || grants is null || shared is null) {
            throw new UnauthorizedAccessException();
        }
        var account = (await session.RequireBrowserSessionAsync(token)).Account;
        if (account.UserId != actor.UserId) {
            throw new UnauthorizedAccessException();
        }
        if (!account.Scopes.Contains(ApiAccessScopeNames.ReadWorkflows) || !account.Scopes.Contains(ApiAccessScopeNames.ExecuteWorkflows)) {
            return new(actor.UserId, new(false, [], []));
        }
        var allowed = AccountResourceAccess.Direct(account, grants.ProfileId, AccountResourceKind.Workflow)
            .Where(pair => pair.Value.HasFlag(AccountResourceRights.Read | AccountResourceRights.Execute))
            .Select(pair => pair.Key).ToHashSet();
        return new(actor.UserId, new(false, allowed, []));
    }

    internal async Task<ConversationWorkflowChoice[]> ChoicesAsync(ConversationReviewSource source, CancellationToken token) {
        var access = await AccessAsync(source, token);
        if (access.Audience is { DirectIds.Count: 0 }) {
            return [];
        }
        var choices = new List<ConversationWorkflowChoice>();
        var query = new WorkflowCatalogSearchQuery(status: WorkflowLifecycleStatus.Active, pageSize: WorkflowCatalogSearchQuery.MaximumPageSize) {
            Audience = access.Audience
        };
        while (true) {
            var page = await search.SearchDefinitionsAsync(query, token);
            foreach (var item in page.Items.Where(item => access.Allows(item.Id.Value))) {
                var choice = new ConversationWorkflowChoice(item.Id.Value, item.VersionId.Value, item.Name);
                if (await ResolveAsync(choice, token) is not null) {
                    choices.Add(choice);
                }
            }
            if (page.PageIndex + 1 >= page.TotalPages) {
                break;
            }
            query = query.WithPage(page.PageIndex + 1);
        }
        var current = await AccessAsync(source, token);
        return choices.Where(choice => current.UserId == access.UserId && current.Allows(choice.Id)).DistinctBy(choice => choice.Id).ToArray();
    }

    private async Task<(WorkflowDefinition Definition, WorkflowNodeId Output)?> ResolveAsync(ConversationWorkflowChoice choice, CancellationToken token) {
        var detail = await catalog.GetDefinitionAsync(new(choice.Id), null, token);
        if (detail is not { Validation.Succeeded: true } || detail.Definition.VersionId.Value != choice.VersionId ||
                !SharedWorkflowExecution.IsSupported(detail.Definition)) {
            return null;
        }
        var definition = detail.Definition;
        if (definition.InputParameters.Any(parameter => parameter.IsRequired && (parameter.Kind != WorkflowInputParameterKind.Text ||
                (string.IsNullOrWhiteSpace(parameter.JsonPath) ? parameter.Key != "text" : parameter.JsonPath != "$.text")))) {
            return null;
        }
        var graph = definition.Graph;
        var starts = graph.Nodes.Where(node => node.Kind == WorkflowNodeKind.Start).Select(node => node.Id).ToHashSet();
        var firstCalls = graph.Edges.Where(edge => starts.Contains(edge.SourceNodeId)).Select(edge => edge.TargetNodeId).ToHashSet();
        var ends = graph.Nodes.Where(node => node.Kind == WorkflowNodeKind.End).Select(node => node.Id).ToHashSet();
        var outputs = graph.Edges.Where(edge => ends.Contains(edge.TargetNodeId)).Select(edge => edge.SourceNodeId).Distinct().ToArray();
        var calls = graph.Nodes.Where(node => node.Kind == WorkflowNodeKind.LlmCall).ToArray();
        if (outputs.Length != 1 || !calls.Any(node => node.Id == outputs[0])) {
            return null;
        }
        foreach (var node in calls) {
            if (node.Settings.ComponentId is not { } id || await components.GetComponentAsync(id, token) is not { Modality: WorkflowModality.Text } component ||
                    firstCalls.Contains(node.Id) && !string.IsNullOrWhiteSpace(component.ModelSettings.InputPath) && component.ModelSettings.InputPath != "$.text" ||
                    (node.Settings.InputShape ?? component.InputShape).Kind is not (WorkflowValueShapeKind.Text or WorkflowValueShapeKind.Json) ||
                    (node.Settings.ResultShape ?? component.ResultShape).Kind is not (WorkflowValueShapeKind.Text or WorkflowValueShapeKind.Json)) {
                return null;
            }
        }
        return (definition, outputs[0]);
    }

    internal async Task<string> RunAsync(ConversationWorkflowChoice choice, ConversationReviewSource source, string input, Guid intent, CancellationToken token) {
        if (intent == Guid.Empty || choice.Id == Guid.Empty || choice.VersionId == Guid.Empty ||
                string.IsNullOrWhiteSpace(input) || input.Length > MaximumInputCharacters) {
            throw new ConversationRejectedException("Choose a workflow and provide 1 to 8,000 characters of input for each step.");
        }
        var access = await AccessAsync(source, token);
        if (!access.Allows(choice.Id)) {
            throw new UnauthorizedAccessException();
        }
        var (definition, output) = await ResolveAsync(choice, token) ??
            throw new ConversationRejectedException("This text workflow has changed or is no longer active. Select it again.");
        var item = new WorkflowCatalogItem(definition.Id, definition.VersionId, definition.Name, definition.Description,
            definition.Status, definition.RuntimePolicy.PreferredBackend, definition.UpdatedAtUtc);
        try {
            var run = accounts.IsPersonal
                ? await StartLocalAsync(item, input, intent, token)
                : await shared!.StartAsync(item, input, intent, token);
            logger.LogInformation("Conversation workflow {WorkflowId} version {VersionId} run {RunId} ended in {State}.",
                item.Id.Value, item.VersionId.Value, run.RunId.Value, run.State);
            var subject = accounts.IsPersonal ? LocalOperatorAuthenticationStateProvider.ActorId : access.UserId.ToString("D");
            if (run.WorkflowId != item.Id || run.VersionId != item.VersionId || run.Origin is not WorkflowLaunchOrigin.Api origin ||
                    origin.CorrelationId != new WorkflowLaunchCorrelationId(intent) || origin.Actor != new WorkflowLaunchActor(WorkflowLaunchActorKind.User, subject) ||
                    (accounts.IsPersonal ? origin.AccountAuthority is not null : origin.AccountAuthority?.AccountId != access.UserId)) {
                throw new UnauthorizedAccessException();
            }
            if (run.State != WorkflowRunState.Completed) {
                throw new ConversationRejectedException($"Workflow run {run.RunId.Value:D} stopped in state {run.State}. Check workflow history.");
            }
            var text = await OutputAsync(run.RunId, output, token);
            var current = await AccessAsync(source, token);
            if (current.UserId != access.UserId || !current.Allows(choice.Id)) {
                throw new UnauthorizedAccessException();
            }
            return text;
        } catch (WorkflowLaunchIdempotencyConflictException) {
            throw new ConversationRejectedException("This workflow request was already submitted with different input. Review the existing run before starting a new one.");
        } catch (Exception error) when (error is not (OperationCanceledException or UnauthorizedAccessException or ConversationRejectedException)) {
            logger.LogWarning("Conversation workflow {WorkflowId} version {VersionId} intent {Intent} failed with {ErrorType}.",
                choice.Id, choice.VersionId, intent, error.GetType().Name);
            throw new ConversationRejectedException("Could not retrieve a complete workflow result. Check workflow history before retrying.");
        }
    }

    private async Task<WorkflowRunSnapshot> StartLocalAsync(WorkflowCatalogItem item, string input, Guid intent, CancellationToken token) {
        var origin = new WorkflowLaunchOrigin.Api(new(WorkflowLaunchActorKind.User, LocalOperatorAuthenticationStateProvider.ActorId), new(intent)) {
            HistoryCaller = PersonalConversationAgents.Caller
        };
        var launch = await launcher.LaunchAsync(new(new WorkflowDefinitionSelection.ExactSavedVersion(item.Id, item.VersionId),
            WorkflowLaunchMode.Production, origin, JsonSerializer.Serialize(new { text = input }), WorkflowLaunchCompletionPolicy.WaitForStopped,
            new WorkflowLaunchIdempotency.CallerSupplied(new($"conversation/{intent:N}"))), token);
        return launch.Run;
    }

    private async Task<string> OutputAsync(WorkflowRunId runId, WorkflowNodeId output, CancellationToken token) {
        var events = await runtime.ListEventsAsync(runId, token);
        var results = events.Where(row => row.RunId == runId && row.NodeId == output && row.Kind == WorkflowEventKind.ExecutorCompleted)
            .Select(row => JsonSerializer.Deserialize<WorkflowEventPayloadEnvelope>(row.PayloadJson, JsonSerializerOptions.Web))
            .Where(payload => payload is { Source: WorkflowEventPayloadSource.CanDoItAllProgress } && payload.NodeId == output).ToArray();
        if (results is not [{ } result]) {
            throw new ConversationRejectedException($"Workflow run {runId.Value:D} has no unambiguous final text result.");
        }
        string? text = result.InlineJson;
        if (result.InlineTruncated && !string.IsNullOrWhiteSpace(result.Reference)) {
            // The event's inline budget also bounds its artifact reference. Match only a unique artifact of this output node.
            var files = await artifacts.ListArtifactsAsync(runId, token);
            var file = files.SingleOrDefault(row => row.RunId == runId && row.NodeId == output &&
                row.Kind is WorkflowArtifactKind.Text or WorkflowArtifactKind.Json &&
                WorkflowPayloadPolicyService.BoundPayload(row.StoragePath, result.Reference.Length) == result.Reference);
            text = file is null ? null : (await content.ReadContentAsync(file, token))?.Content;
        } else if (result.InlineTruncated) {
            throw new ConversationRejectedException($"Workflow run {runId.Value:D} did not retain the complete result. Enable text and JSON artifacts.");
        }
        return !string.IsNullOrWhiteSpace(text) ? text.Trim()
            : throw new ConversationRejectedException($"Workflow run {runId.Value:D} has no complete output. Check workflow artifact settings.");
    }
}
