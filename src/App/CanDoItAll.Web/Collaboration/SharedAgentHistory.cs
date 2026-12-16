using System.Text.Json;
using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Collaboration;

public sealed record SharedAgentThread(Guid AgentId, Guid SessionId, string Title, Guid? ProjectId, Guid? LifetimeId,
    SharedAttachment? File, IReadOnlyList<SharedAssistantTurn> Turns, Guid? Revision = null, string? ContentHash = null);

internal sealed class SharedAgentHistory(SharedResourceAuthorization resources, SharedProjectAssistant assistant,
    AccountAgentConversationStore store, SharedProjectPortfolio projects, SharedProjectFileAccess files,
    IOptions<WorkspaceHostingOptions> hosting, TimeProvider clock) {
    private async Task<AgentConversationOwner> RequireOwnerAsync(Guid agentId, CancellationToken token) {
        var access = await resources.ReadAsync(AccountResourceKind.Agent, token);
        var host = hosting.Value;
        if (host.Mode != WorkspaceHostingMode.Shared || host.ProfileId != resources.ProfileId || !host.IsValid() ||
            !access.Has(agentId, AccountResourceRights.Read | AccountResourceRights.Execute)) {
            throw new UnauthorizedAccessException();
        }
        return new(host.InstanceId, host.ProfileId, access.AccountId, agentId);
    }

    private async Task<SharedAttachment?> RequireContextAsync(AgentDefinition agent, AgentThreadContext context, CancellationToken token, IReadOnlyList<SharedAssistantTurn>? turns = null) {
        if (turns?.Any(turn => turn.UsedGantt || turn.Sources.Length != 0) != true && context == new AgentThreadContext(null, null, null, null, null)) {
            return null;
        }
        var profile = resources.ProfileId;
        if (context.ProjectId is not { } project || context.LifetimeId is not { } lifetime ||
            !SharedProjectAssistant.Permits(agent, AgentProjectStructureAccessMetadata.Read(agent.ConfigurationJson), project, lifetime, profile)) {
            throw new UnauthorizedAccessException();
        }
        await projects.RequireStructureAsync(new(profile, project, lifetime), false, token);
        if (turns?.Any(turn => turn.UsedGantt) == true) {
            await projects.RequireFeatureAsync(new(profile, project, lifetime), ProjectWorkspaceFeatures.Gantt, token);
        }
        if (turns is not null) {
            await assistant.RequireSourcesAsync(agent, new(profile, project, lifetime), turns, token);
        }
        if (context is { NodeId: null, ContentHash: null, BindingHash: null }) {
            return null;
        }
        var policy = AgentWorkspaceToolAccessMetadata.Read(agent.ConfigurationJson);
        if (context.NodeId is not { } node) {
            throw new UnauthorizedAccessException();
        }
        var selected = await files.FindAsync(project, lifetime, node, token);
        if (selected is null || selected.BindingHash != context.BindingHash ||
            !SharedProjectAssistant.CanReceiveDocument(policy, selected)) {
            throw new UnauthorizedAccessException();
        }
        var current = await files.ReadForModelAsync(project, lifetime, node, token);
        if (current.File.BindingHash != context.BindingHash || current.ContentHash != context.ContentHash ||
            current.File.StorageId != current.StorageId || !SharedProjectAssistant.CanReceiveDocument(policy, current.File)) {
            throw new UnauthorizedAccessException();
        }
        return current.File;
    }

    private static AgentThreadContext ContextOf(SharedAgentThread thread) =>
        new(thread.ProjectId, thread.LifetimeId, thread.File?.NodeId, thread.File?.BindingHash, thread.ContentHash);

    public async Task<bool> IsFileCurrentAsync(SharedAgentThread thread, CancellationToken token) {
        try {
            var agent = await assistant.RequireAgentAsync(thread.AgentId, token);
            return await RequireContextAsync(agent, ContextOf(thread), token, thread.Turns) == thread.File;
        } catch (Exception error) when (error is UnauthorizedAccessException or FileNotFoundException) {
            return false;
        }
    }

    public async Task<IReadOnlyList<ChatSessionSummaryRecord>> ListAsync(Guid agentId, CancellationToken token) {
        var owner = await RequireOwnerAsync(agentId, token);
        var agent = await assistant.RequireAgentAsync(agentId, token);
        var rows = await store.ListAsync(owner, token);
        var visible = new Dictionary<AgentThreadContext, bool>();
        var result = new List<ChatSessionSummaryRecord>();
        foreach (var row in rows) {
            if (!visible.ContainsKey(row.Context)) {
                try {
                    await RequireContextAsync(agent, row.Context, token);
                    visible.Add(row.Context, true);
                } catch (Exception failure) when (failure is UnauthorizedAccessException or FileNotFoundException) {
                    visible.Add(row.Context, false);
                }
            }
            if (visible[row.Context]) {
                result.Add(new(row.SessionId, agentId, row.Title, row.CreatedAtUtc, row.UpdatedAtUtc, row.TurnCount * 2, string.Empty, 0, false));
                if (result.Count == AgentThreadHistoryDialog.MaxThreadCount) {
                    break;
                }
            }
        }
        await RevalidateAsync(owner, agent, token);
        return result;
    }

    public async Task<SharedAgentThread> ReadAsync(Guid agentId, Guid sessionId, CancellationToken token) {
        var owner = await RequireOwnerAsync(agentId, token);
        var agent = await assistant.RequireAgentAsync(agentId, token);
        var row = await store.ReadAsync(owner, sessionId, token);
        var turns = JsonSerializer.Deserialize<SharedAssistantTurn[]>(row.TurnsJson);
        if (turns is null || turns.Length != row.TurnCount) {
            throw new InvalidDataException("Incomplete agent conversation.");
        }
        var file = await RequireContextAsync(agent, new(row.ProjectId, row.LifetimeId, row.NodeId, row.BindingHash, row.ContentHash),
            token, turns);
        await RevalidateAsync(owner, agent, token);
        return new(agentId, sessionId, row.Title, row.ProjectId, row.LifetimeId, file, turns, row.ConcurrencyToken, row.ContentHash);
    }

    public async Task<SharedAgentThread> SaveAsync(SharedAgentThread thread, CancellationToken token) {
        var owner = await RequireOwnerAsync(thread.AgentId, token);
        var agent = await assistant.RequireAgentAsync(thread.AgentId, token);
        var context = ContextOf(thread);
        if (thread.SessionId == Guid.Empty || thread.Turns.Count == 0 || thread.Title.Length > 256 ||
            await RequireContextAsync(agent, context, token, thread.Turns) != thread.File) {
            throw new UnauthorizedAccessException();
        }
        var snapshot = thread.Turns.ToArray();
        await RevalidateAsync(owner, agent, token);
        var revision = await store.SaveAsync(owner, thread.SessionId, thread.Revision, context, thread.Title,
            JsonSerializer.Serialize(snapshot), snapshot.Length, clock.GetUtcNow(), token);
        return thread with { Revision = revision, Turns = snapshot };
    }

    private async Task RevalidateAsync(AgentConversationOwner owner, AgentDefinition agent, CancellationToken token) {
        if (owner != await RequireOwnerAsync(agent.Id, token) ||
            agent.UpdatedAtUtc != (await assistant.RequireAgentAsync(agent.Id, token)).UpdatedAtUtc) {
            throw new UnauthorizedAccessException();
        }
    }
}
