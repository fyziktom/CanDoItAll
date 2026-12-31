using CanDoItAll.AppComponents;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework.Pages.Navigation;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.CrmHr.Pages;
using CanDoItAll.Modules.Processes.Pages;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using Microsoft.AspNetCore.WebUtilities;

namespace CanDoItAll.Web.Collaboration;

internal sealed record WorkSearch(ConversationTargetKind Kind, string Term);
internal sealed record WorkPreview(ConversationLink Target, string Description, string? Source = null);

internal sealed class SharedWorkLinks(SharedProjectWebSession session, IConversationAccounts accounts,
    IPartyRecordQueryService directory, CrmService crm, SharedAutomationReader automation, SharedAutomationActivity activity) {
    private const string DirectoryPath = "/crm-hr/directory";
    private const string CrmPath = "/crm-hr/crm";
    private static readonly Dictionary<string, ConversationTargetKind> Sources = new(StringComparer.OrdinalIgnoreCase) {
        ["contact"] = ConversationTargetKind.Contact,
        ["account"] = ConversationTargetKind.CrmAccount,
        ["opportunity"] = ConversationTargetKind.CrmOpportunity,
        ["interaction"] = ConversationTargetKind.CrmInteraction,
        ["workflow"] = ConversationTargetKind.WorkflowDefinition,
        ["process"] = ConversationTargetKind.ProcessDefinition,
        ["workflow-run"] = ConversationTargetKind.WorkflowExecution,
        ["process-run"] = ConversationTargetKind.ProcessExecution
    };

    internal static WorkSearch? Parse(string text) {
        var colon = text.IndexOf(':');
        return colon > 0 && Sources.TryGetValue(text[..colon].Trim(), out var kind)
            ? new(kind, text[(colon + 1)..].Trim()) : null;
    }

    internal static bool Supports(ConversationTargetKind kind) => Sources.ContainsValue(kind);

    private async Task<ApiSessionIdentity> RequireViewerAsync(Guid user, CancellationToken token) {
        var (_, account) = await session.RequireBrowserSessionAsync(token);
        if (account.UserId != user || !SharedConversationAccounts.IsPerson(account)) {
            throw new UnauthorizedAccessException();
        }
        return account;
    }

    internal static bool Allowed(ApiSessionIdentity viewer, ConversationTargetKind kind) {
        if (!SharedConversationAccounts.IsPerson(viewer)) {
            return false;
        }
        var path = kind switch {
            ConversationTargetKind.Contact => DirectoryPath,
            ConversationTargetKind.CrmAccount or ConversationTargetKind.CrmOpportunity or ConversationTargetKind.CrmInteraction => CrmPath,
            ConversationTargetKind.WorkflowDefinition => WorkflowsUrlCodec.Path,
            ConversationTargetKind.ProcessDefinition => ProcessWorkspaceUrlCodec.CatalogPath(null),
            ConversationTargetKind.WorkflowExecution or ConversationTargetKind.ProcessExecution => null,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return path is null || SharedWorkspaceNavigation.Resolve(path, viewer, false) != SharedWorkspacePage.Unavailable;
    }

    internal async Task<IReadOnlyList<ConversationLink>> SearchAsync(WorkSearch query, Guid user, CancellationToken token) {
        var viewer = await RequireViewerAsync(user, token);
        if (!Allowed(viewer, query.Kind)) {
            return [];
        }
        if (query.Term.Length > 100) {
            throw new ConversationRejectedException("Use a shorter search term.");
        }
        IReadOnlyList<ConversationLink> result;
        switch (query.Kind) {
            case ConversationTargetKind.CrmAccount or ConversationTargetKind.CrmOpportunity or ConversationTargetKind.CrmInteraction:
                var records = await crm.FindLinkTargetsAsync(CrmKind(query.Kind), query.Term, null, token);
                result = records.Select(row => Crm(query.Kind, row)).ToArray();
                break;
            case ConversationTargetKind.Contact:
                var contacts = await directory.SearchAsync(new(query.Term, Scope: PartyRecordScope.People,
                    PageSize: CollaborationListWindow.Size), token);
                result = contacts.Items.Where(Visible).Select(Contact).ToArray();
                break;
            case ConversationTargetKind.WorkflowDefinition:
                var workflows = await automation.WorkflowCatalogAsync(1, query.Term, null, null, token);
                result = workflows.Cards.Where(card => card.Target is not null)
                    .Select(card => Workflow(card.Id, card.Target!.VersionId, card.Name)).ToArray();
                break;
            case ConversationTargetKind.ProcessDefinition:
                var processes = await automation.ProcessesAsync(new(query.Term, null, ProcessDefinitionCatalogScopeKind.All,
                    CollaborationListWindow.Size), token);
                result = processes.Catalog.Items.Select(item => Process(item.Key, item.Name)).ToArray();
                break;
            case ConversationTargetKind.ProcessExecution or ConversationTargetKind.WorkflowExecution:
                var runs = await activity.ReadAsync(Resource(query.Kind), null, new(query.Term, 30, 1, false), token);
                result = runs.Items.Select(item => Run(query.Kind, item)).ToArray();
                break;
            default:
                return [];
        }
        return Allowed(await RequireViewerAsync(user, token), query.Kind) ? result : [];
    }

    internal async Task<ConversationLink?> ResolveAsync(ConversationReference target, Guid user, CancellationToken token) {
        if (!Supports(target.Kind) || target.Id == Guid.Empty || target.ProjectId.HasValue ||
            !Allowed(await RequireViewerAsync(user, token), target.Kind)) {
            return null;
        }
        switch (target.Kind) {
            case ConversationTargetKind.CrmAccount or ConversationTargetKind.CrmOpportunity or ConversationTargetKind.CrmInteraction
                when target.LifetimeId is null:
                var records = await crm.FindLinkTargetsAsync(CrmKind(target.Kind), string.Empty, target.Id, token);
                return records is [var row] && Allowed(await RequireViewerAsync(user, token), target.Kind) ? Crm(target.Kind, row) : null;
            case ConversationTargetKind.WorkflowDefinition when target.LifetimeId is { } version && version != Guid.Empty:
                var workflow = await automation.WorkflowGraphAsync(target.Id, version, token);
                if (workflow is null || workflow.Item.Id.Value != target.Id || workflow.Item.VersionId.Value != version) {
                    return null;
                }
                var viewer = await RequireViewerAsync(user, token);
                if (!workflow.IsCurrent && SharedWorkspaceNavigation.Resolve(WorkflowsUrlCodec.Path, viewer, false) == SharedWorkspacePage.Native) {
                    return null;
                }
                return Workflow(target.Id, version, workflow.Item.Name);
            case ConversationTargetKind.ProcessDefinition when target.LifetimeId is null:
                var key = await automation.ResolveProcessKeyAsync(target.Id, token);
                if (key is null || await automation.ProcessGraphAsync(key, token) is not { } process) {
                    return null;
                }
                var link = Process(process.Canvas.DefinitionKey, "Process definition");
                return link.Reference == target ? link : null;
            default:
                return (await PreviewAsync(target, token))?.Target;
        }
    }

    internal async Task<WorkPreview?> PreviewAsync(ConversationReference target, CancellationToken token) {
        if (target is not { Id: var id, LifetimeId: null, ProjectId: null } || id == Guid.Empty || !Supports(target.Kind)) {
            return null;
        }
        var user = (await accounts.RequireCurrentAsync(token)).UserId;
        var viewer = await RequireViewerAsync(user, token);
        if (!Allowed(viewer, target.Kind)) {
            return null;
        }
        WorkPreview? result = null;
        if (target.Kind == ConversationTargetKind.Contact) {
            var party = await directory.GetAsync(id, cancellationToken: token);
            if (party is not null && Visible(party)) {
                var native = SharedWorkspaceNavigation.Resolve(DirectoryPath, viewer, false) == SharedWorkspacePage.Native;
                result = new(Contact(party), party.Summary,
                    native ? QueryHelpers.AddQueryString(DirectoryPath, DirectoryUrlCodec.PartyKey, id.ToString("D")) : null);
            }
        } else if (target.Kind is ConversationTargetKind.WorkflowExecution or ConversationTargetKind.ProcessExecution) {
            var page = await activity.ReadAsync(Resource(target.Kind), null, new(string.Empty, 30, 1, false), token, id);
            if (page.Items.SingleOrDefault(item => item.RunId == id) is { } run) {
                result = new(Run(target.Kind, run), $"{run.State} · Updated {run.Updated:u} · Run {run.RunId:D}");
            }
        }
        return Allowed(await RequireViewerAsync(user, token), target.Kind) && result?.Target.Reference == target ? result : null;
    }

    internal static bool Visible(PartyRecordQueryItem item) => item.PartyType == PartyType.Person && !item.IsSensitive &&
        item.LifecycleStatus != PartyLifecycleStatus.Archived && !string.IsNullOrWhiteSpace(item.DisplayName);

    internal static ConversationLink Contact(PartyRecordQueryItem person) =>
        new(new(ConversationTargetKind.Contact, person.Id), person.DisplayName, $"/conversations/contact/{person.Id:D}");

    private static CrmLinkKind CrmKind(ConversationTargetKind kind) => kind switch {
        ConversationTargetKind.CrmAccount => CrmLinkKind.Account,
        ConversationTargetKind.CrmOpportunity => CrmLinkKind.Opportunity,
        ConversationTargetKind.CrmInteraction => CrmLinkKind.Interaction,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal static ConversationLink Crm(ConversationTargetKind kind, CrmLinkTarget target) {
        var account = QueryHelpers.AddQueryString(CrmPath, CrmUrlCodec.AccountKey, target.AccountId.ToString("D"));
        var route = CrmKind(kind) switch {
            CrmLinkKind.Account when target.AccountId == target.Id => account,
            CrmLinkKind.Opportunity => QueryHelpers.AddQueryString(account, CrmUrlCodec.OpportunityKey, target.Id.ToString("D")),
            CrmLinkKind.Interaction => QueryHelpers.AddQueryString(account, CrmUrlCodec.InteractionKey, target.Id.ToString("D")),
            _ => throw new ArgumentException("The CRM account does not match the target.", nameof(target))
        };
        return new(new(kind, target.Id), target.Title, route);
    }

    internal static ConversationLink Workflow(Guid id, Guid version, string name) =>
        new(new(ConversationTargetKind.WorkflowDefinition, id, LifetimeId: version), name,
            QueryHelpers.AddQueryString(WorkflowsUrlCodec.DefinitionPath(id), "version", version.ToString("D")));

    internal static ConversationLink Process(ProcessDefinitionCatalogItemKey key, string name) =>
        new(new(ConversationTargetKind.ProcessDefinition, ProcessDefinitionCatalogProjectionService.CreateDefinitionId(key).Value), name,
            QueryHelpers.AddQueryString(ProcessWorkspaceUrlCodec.WorkspacePath(null), ProcessWorkspaceUrlCodec.DefinitionKey, key.Value));

    private static AccountResourceKind Resource(ConversationTargetKind kind) => kind switch {
        ConversationTargetKind.WorkflowExecution => AccountResourceKind.Workflow,
        ConversationTargetKind.ProcessExecution => AccountResourceKind.Process,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal static ConversationLink Run(ConversationTargetKind kind, RunActivityItem item) {
        var path = kind switch {
            ConversationTargetKind.WorkflowExecution => "workflow-run",
            ConversationTargetKind.ProcessExecution => "process-run",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return new(new(kind, item.RunId), $"{item.Name} · {item.State} · {item.Updated:u}", $"/conversations/{path}/{item.RunId:D}");
    }
}
