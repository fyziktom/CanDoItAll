using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Projects.Pages;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workbench.Pages;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Collaboration;

internal static class ConversationLinkRegistration {
    internal static bool AllowsVoice(ApiSessionIdentity account) =>
        account.Scopes.Contains(ApiAccessScopeNames.ReadAgents) && account.Scopes.Contains(ApiAccessScopeNames.ExecuteAgents);

    public static IServiceCollection AddConversationLinks(this IServiceCollection services) {
        services.AddScoped<IConversationLinks, ConversationLinks>();
        services.AddScoped<SharedWorkLinks>();
        services.AddScoped<IConversationWorkLinks>(provider => provider.GetRequiredService<SharedWorkLinks>());
        services.AddScoped<ConversationProjectFiles>();
        services.AddScoped<IConversationTaskActions, ConversationTaskService>();
        services.AddScoped<Func<SharedAgentConversations>>(provider => provider.GetRequiredService<SharedAgentConversations>);
        services.AddScoped<IConversationAgentRuntime, ConversationAgentRuntime>();
        services.AddScoped<ConversationAgentActions>();
        services.AddScoped<ConversationWorkflowRunner>();
        services.AddScoped<ReadConversationVoiceAccess>(provider => provider.GetRequiredService<SharedProjectAssistant>().VoiceAccessAsync);
        services.AddScoped<ReadConversationVoiceCaller>(provider => {
            var session = provider.GetRequiredService<SharedProjectWebSession>();
            var accounts = provider.GetRequiredService<IConversationAccounts>();
            return async token => {
                var person = await accounts.RequireCurrentAsync(token);
                var (account, caller) = await session.RequireAgentSessionAsync(token);
                if (account.UserId != person.UserId || !AllowsVoice(account)) {
                    throw new UnauthorizedAccessException();
                }
                return (person.UserId, caller);
            };
        });
        services.AddScoped<CanGenerateConversationSummary>(provider => {
            var session = provider.GetRequiredService<SharedProjectWebSession>();
            return async (userId, token) => {
                var account = await session.RequireAccountAsync(token);
                if (account.UserId != userId) {
                    throw new UnauthorizedAccessException();
                }
                return account.Scopes.Contains(ApiAccessScopeNames.ReadLlmChats) &&
                    account.Scopes.Contains(ApiAccessScopeNames.ManageLlmChats) &&
                    account.Scopes.Contains(ApiAccessScopeNames.ExecuteLlmChats);
            };
        });
        services.AddScoped<ConversationSummaryService>();
        return services;
    }
}

internal sealed class ConversationLinks(SharedProjectPortfolio projects, SharedProjectStructure structure,
    IConversationAccounts accounts, TimeProvider clock, IConversationWorkLinks work,
    SharedAdviceLinks? advice = null, SharedAgentHistory? history = null) : IConversationLinks {
    public async Task<IReadOnlyList<ConversationLink>> SearchAsync(string query, CancellationToken token = default) {
        var actor = await accounts.RequireCurrentAsync(token);
        if (SharedWorkLinks.Parse(query) is { } search) {
            return await work.SearchAsync(search, actor.UserId, token);
        }
        var parts = query.Split(" /", 2, StringSplitOptions.TrimEntries);
        var matches = await projects.SearchAsync(parts[0], token);
        IReadOnlyList<ConversationLink> results;
        if (parts.Length == 1) {
            results = matches.Select(ProjectLink).ToArray();
        } else {
            var exact = matches.Where(row => row.Name.Equals(parts[0], StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            var project = exact.Length == 1 ? exact[0] : matches.Count == 1 ? matches[0] : null;
            if (project is null) {
                throw new ConversationRejectedException("Choose a single project by name before searching its contents.");
            }
            var graph = await structure.ReadForLinksAsync(project.Id, clock.GetUtcNow(), token);
            if (graph.Project.LifetimeId != project.LifetimeId) {
                throw new ConversationRejectedException("The project changed. Search again.");
            }
            results = graph.Nodes.Where(node => CanLink(node) && node.Title.Contains(parts[1], StringComparison.OrdinalIgnoreCase))
                .OrderBy(node => node.Title, StringComparer.OrdinalIgnoreCase).ThenBy(node => node.RecordId)
                .SelectMany(node => NodeLinks(graph, node)).Take(50).ToArray();
        }
        if ((await accounts.RequireCurrentAsync(token)).UserId != actor.UserId) {
            throw new UnauthorizedAccessException();
        }
        return results;
    }

    public async Task<ConversationLink?> ResolveAsync(ConversationReference reference, CancellationToken token = default) {
        var actor = await accounts.RequireCurrentAsync(token);
        var workTarget = SharedWorkLinks.Supports(reference.Kind);
        if (reference.Id == Guid.Empty || !workTarget && reference.Kind != ConversationTargetKind.AgentTranscript &&
            (reference.LifetimeId is not { } lifetime || lifetime == Guid.Empty)) {
            return null;
        }
        ConversationLink? link = null;
        try {
            if (workTarget) {
                link = await work.ResolveAsync(reference, actor.UserId, token);
            } else if (reference is { Kind: ConversationTargetKind.AgentTranscript, ProjectId: null, LifetimeId: null }) {
                if (history is not null && await history.ReadShareAsync(reference.Id, token) is not null) {
                    link = new(reference, "Shared agent transcript", $"/conversations/transcript/{reference.Id:D}");
                }
            } else if (reference.Kind is ConversationTargetKind.ProcessRun or ConversationTargetKind.ProcessRecommendation) {
                link = advice is null ? null : await advice.ResolveAsync(reference, token);
            } else if (reference.Kind == ConversationTargetKind.Project && reference.ProjectId is null) {
                var project = await projects.RequireProjectAsync(reference.Id, token);
                link = ProjectLink(project);
            } else if (reference.ProjectId is { } id && id != Guid.Empty) {
                var graph = reference.Kind == ConversationTargetKind.GanttTask
                    ? await structure.ReadForLinksAsync(id, clock.GetUtcNow(), token)
                    : await structure.ReadAsync(id, token);
                var node = graph.Nodes.SingleOrDefault(node => node.RecordId == reference.Id);
                if (node is not null && CanLink(node)) {
                    link = NodeLinks(graph, node).FirstOrDefault(candidate => candidate.Reference == reference);
                }
            }
        } catch (UnauthorizedAccessException) {
            return null;
        }
        if ((await accounts.RequireCurrentAsync(token)).UserId != actor.UserId) {
            throw new UnauthorizedAccessException();
        }
        return link?.Reference == reference ? link : null;
    }

    internal static string MemberLink(Guid projectId, Guid lifetimeId) =>
        $"{SharedWorkspaceNavigation.ProjectsPath}?project={projectId:D}&lifetime={lifetimeId:D}";

    private ConversationLink ProjectLink(SharedProjectSummary project) =>
        new(new(ConversationTargetKind.Project, project.Id, LifetimeId: project.LifetimeId), project.Name,
            accounts.IsPersonal ? ProjectsUrlCodec.Dashboard(project.Id) : MemberLink(project.Id, project.LifetimeId));

    private static bool CanLink(SharedStructureItem node) => node.RecordId != Guid.Empty && !string.IsNullOrWhiteSpace(node.Title)
        && node.Kind is not (ProjectObjectType.SecretReference or ProjectObjectType.ProjectRoot);

    private IEnumerable<ConversationLink> NodeLinks(SharedStructureGraph graph, SharedStructureItem node) {
        var kind = node.Kind switch {
            ProjectObjectType.File => ConversationTargetKind.File,
            ProjectObjectType.WorkItem => ConversationTargetKind.Task,
            ProjectObjectType.WorkflowDefinition => ConversationTargetKind.Workflow,
            ProjectObjectType.ProcessDefinition => ConversationTargetKind.Process,
            _ => ConversationTargetKind.Node
        };
        var target = new ConversationReference(kind, node.RecordId, graph.Project.ProjectId, graph.Project.LifetimeId);
        var anchor = new ProjectStructureAnchor(node.RecordId, graph.Project.LifetimeId);
        var route = kind == ConversationTargetKind.File && !accounts.IsPersonal
            ? $"/resources?project={graph.Project.ProjectId:D}&lifetime={graph.Project.LifetimeId:D}&file={node.RecordId:D}"
            : ProjectStructureUrlCodec.ObjectRoute(graph.Project.ProjectId, anchor);
        yield return new(target, node.Title, route);
        if (graph.CanLinkGanttTask(node)) {
            yield return new(target with { Kind = ConversationTargetKind.GanttTask }, node.Title,
                ProjectStructureUrlCodec.ObjectRoute(graph.Project.ProjectId, anchor, ProjectStructureView.Gantt));
        }
    }
}
