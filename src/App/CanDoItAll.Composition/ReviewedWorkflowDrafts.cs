using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.RemoteInstances;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Composition;

public sealed record ReviewedModelRequirement(int Index, IReadOnlyList<RemoteTemplateModelOption> Choices);
public sealed record ReviewedWorkflowDraftPlan(IReadOnlyList<ReviewedModelRequirement> Requirements, Guid? ExistingDraft);

public sealed class ReviewedWorkflowDrafts(SharedTransferInbox inbox, RemoteWorkflowDraftWriter writer,
    RemoteTemplateProviderCatalog providers, IWorkflowExecutorCatalog executors, IAgentFrameworkWorkspaceService workspace,
    IOptions<SharedTransferOptions> options) {
    public async Task<ReviewedWorkflowDraftPlan> PreviewAsync(Guid id, CancellationToken token) {
        var (candidate, document) = await ReadAsync(id, token);
        return new(await ChoicesAsync(id, document, token), candidate.Approval.DraftId);
    }

    public async Task<Guid> CreateAsync(Guid id, Guid expectedRevision, IReadOnlyList<SharedWorkflowModelBinding> requested, CancellationToken token) {
        var (candidate, document) = await ReadAsync(id, token);
        if (candidate.State == SharedTransferState.DraftCreated && candidate.Approval.DraftId is { } existing) {
            return existing;
        }
        if (candidate.Revision != expectedRevision) {
            throw new InvalidOperationException("The workflow proposal changed. Refresh the review.");
        }
        var bindings = candidate.State == SharedTransferState.CreatingDraft ? candidate.Approval.DraftBindings
            ?? throw new InvalidDataException("The reserved workflow model choices are missing.") : requested.ToArray();
        var choices = bindings.Select(binding => new RemoteTemplateModelChoice(binding.ProviderId, binding.Model)).ToArray();
        var requirements = await ChoicesAsync(id, document, token);
        if (requirements.Count != choices.Length || requirements.Any(requirement =>
                !requirement.Choices.Any(option => option.Choice == choices[requirement.Index]))) {
            throw new InvalidOperationException("Select a compatible destination model for every workflow requirement.");
        }
        var original = await workspace.ReadAgentDecisionDataPolicyContextAsync(token);
        var reserved = await inbox.ReserveDefinitionDraftAsync(candidate, bindings, token);
        var draft = await writer.CreateAsync(id, document, choices, original,
            current => new ValueTask(inbox.RequireReservedDefinitionAsync(id, reserved, current)), token, keepPrivate: true);
        await inbox.CompleteDefinitionDraftAsync(id, reserved, draft, token);
        return draft;
    }

    private async Task<(SharedApprovedDefinition Candidate, RemoteWorkflowDocument Document)> ReadAsync(Guid id, CancellationToken token) {
        if (!options.Value.Enabled || !options.Value.EnableWorkflowDrafts) {
            throw new UnauthorizedAccessException();
        }
        var candidate = await inbox.ReadApprovedDefinitionAsync(id, SharedSubmissionKind.Workflow, PersonalWorkflowSubmission.DefinitionPath, token);
        var document = JsonSerializer.Deserialize<RemoteWorkflowDocument>(candidate.Content, JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("The reviewed workflow definition is empty.");
        document = RemoteWorkflowImportFeature.ValidateForImport(document, executors);
        if (document.Row.Id != candidate.Manifest.SourceId || document.Row.VersionId != candidate.Manifest.SourceRevision ||
                document.Row.Name != candidate.Manifest.Name) {
            throw new InvalidDataException("The workflow identity differs from its reviewed manifest.");
        }
        return (candidate, document);
    }

    private async Task<IReadOnlyList<ReviewedModelRequirement>> ChoicesAsync(Guid id, RemoteWorkflowDocument document, CancellationToken token) {
        if (document.Models.Count == 0) {
            return [];
        }
        var available = await providers.ListAsync(id, document.Row.PublisherId, token, RemoteTemplateKind.Workflow);
        return document.Models.Select((requirement, index) => new ReviewedModelRequirement(index,
            available.Where(option => option.Supports(requirement)).ToArray())).ToArray();
    }
}
