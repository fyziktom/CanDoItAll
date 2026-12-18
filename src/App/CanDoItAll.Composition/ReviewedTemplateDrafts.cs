using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Composition;

public sealed record ReviewedTemplateDraftPlan(string Summary, string Detail, Guid? ExistingDraft);

public sealed class ReviewedTemplateDrafts(SharedTransferInbox inbox, ISharedTransferSession session, IOptions<SharedTransferOptions> options,
    IAgentFrameworkWorkspaceService agents, IProcessAuthoringContext context, IProcessAuthoringStore processes,
    ProcessAuthoringWorkspace authoring, ProcessExecutableDefinitionResolver resolver) {
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) {
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public async Task<ReviewedTemplateDraftPlan> PreviewAsync(Guid id, SharedSubmissionKind kind, CancellationToken token) {
        var candidate = await ReadAsync(id, kind, token);
        if (kind == SharedSubmissionKind.AgentTemplate) {
            var agent = ReadAgent(candidate);
            var capabilities = string.Join(", ", agent.Capabilities.Select(item => $"{item.Kind} · {item.Key}"));
            return new($"Draft agent · {agent.RoleTitle} · {agent.Capabilities.Count} capabilities to review separately",
                string.Join(Environment.NewLine, agent.Summary, agent.Instructions, capabilities), candidate.Approval.DraftId);
        }
        var plan = await ReviewedProcessTransfer.ReviewAsync(candidate, authoring, resolver, token);
        var definition = plan.Content.Definition;
        return new($"Global process draft · {definition.RoleUsages.Count} roles · {definition.Steps.Count} steps",
            string.Join(Environment.NewLine, definition.Summary, string.Join(" → ", definition.Steps.Select(step => step.Key)), plan.Bindings),
            candidate.Approval.DraftId);
    }

    public async Task<Guid> CreateAsync(Guid id, SharedSubmissionKind kind, Guid revision, CancellationToken token) {
        var candidate = await ReadAsync(id, kind, token);
        if (candidate.State == SharedTransferState.DraftCreated && candidate.Approval.DraftId is { } existing) {
            return existing;
        }
        if (candidate.Revision != revision) {
            throw new TransferTicketException("The reviewed version changed. Open the ticket again.");
        }
        Guid reserved;
        Guid draft;
        if (kind == SharedSubmissionKind.AgentTemplate) {
            var agent = ReadAgent(candidate);
            var workspace = await agents.ReadAgentDecisionDataPolicyContextAsync(token);
            reserved = await inbox.ReserveDefinitionDraftAsync(candidate, [], token);
            await inbox.RequireReservedDefinitionAsync(id, reserved, token);
            draft = await agents.ImportRemoteAgentTemplateAsync(id, agent with { Capabilities = [] }, workspace, token);
        } else {
            var process = (await ReviewedProcessTransfer.ReviewAsync(candidate, authoring, resolver, token)).Content;
            var key = new ProcessDefinitionCatalogItemKey($"transfer-{id:N}");
            var address = await context.CaptureReadAddressAsync(ProcessWorkspaceShellScope.Global, key, token);
            process.Definition.Key = key.Value;
            var content = process with {
                Base = new("reviewed-transfer", candidate.Manifest.SourceRevision.ToString("D"), "sha256:" + candidate.Approval.ReviewedDigest.ToLowerInvariant())
            };
            var fingerprint = ProcessAuthoringCodec.Hash(ProcessAuthoringCodec.Write(content));
            reserved = await inbox.ReserveDefinitionDraftAsync(candidate, [], token);
            await inbox.RequireReservedDefinitionAsync(id, reserved, token);
            var receipt = await processes.CommitAsync(new(address, context.CallerId, id, fingerprint, 0, content,
                ProcessAuthoringLifecycle.Draft, false), token);
            if (receipt is not { Outcome: ProcessAuthoringOutcome.Accepted, Snapshot: { Lifecycle: ProcessAuthoringLifecycle.Draft, PublishedId: null } }) {
                throw new TransferTicketException("The destination process key is already in use. No published definition was replaced.");
            }
            draft = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(key).Value;
        }
        await inbox.CompleteDefinitionDraftAsync(id, reserved, draft, token);
        return draft;
    }

    private async Task<SharedApprovedDefinition> ReadAsync(Guid id, SharedSubmissionKind kind, CancellationToken token) {
        if (!options.Value.Enabled || !options.Value.EnableTemplateDrafts || !(await session.CurrentAsync(token)).Administrator) {
            throw new UnauthorizedAccessException();
        }
        var path = kind switch {
            SharedSubmissionKind.AgentTemplate => PersonalTemplateSubmission.AgentFile,
            SharedSubmissionKind.Process => PersonalTemplateSubmission.ProcessFile,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var candidate = await inbox.ReadApprovedDefinitionAsync(id, kind, path, token);
        if (candidate.Manifest.SourceRevision != PersonalTemplateSubmission.Revision(candidate.Content)) {
            throw new InvalidDataException("The template revision does not describe the submitted bytes.");
        }
        return candidate;
    }

    private static RemoteAgentTemplate ReadAgent(SharedApprovedDefinition candidate) {
        var agent = JsonSerializer.Deserialize<RemoteAgentTemplate>(candidate.Content, Format);
        if (agent is not { AvatarImageUrl: null, PreferredModel: null, Capabilities.Count: <= 256 } ||
                agent.Id != candidate.Manifest.SourceId || agent.PublisherId != candidate.Manifest.SourceProfileId ||
                agent.Name != candidate.Manifest.Name || agent.Capabilities.Any(item => item is null || item.InlineSkill is not null ||
                    !Enum.IsDefined(item.Kind) || string.IsNullOrWhiteSpace(item.Key))) {
            throw new InvalidDataException("The agent details do not match the reviewed template.");
        }
        return agent;
    }
}
