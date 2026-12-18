using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.Modules.Projects;

internal sealed class ProjectsExecutionAuthorityProvider(ProjectWriteAdmissionService admissions)
    : IAgentExecutionSourceAuthorityProvider
{
    public string SourceKind => ProjectsAgentChatContextBuilder.SourceKind;

    public ValueTask<AgentExecutionSourceAuthorityDecision> ResolveAsync(
        AgentExecutionSourceAuthorityRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Guid.TryParse(request.SourceId.Value, out var projectId) && projectId != Guid.Empty)
        {
            return ProjectAgentAccessPolicy.ResolveExecutionAuthorityAsync(request, projectId, admissions, cancellationToken);
        }

        if (request.ObservedWorkspaceScope is not null && !request.IsCapturedSandboxRevalidation)
        {
            throw new AgentExecutionAuthorityMismatchException(
                $"The projects source '{request.SourceId.Value}' published workspace scope '{request.ObservedWorkspaceScope.DisplayName}' without a selected project.");
        }

        var agent = request.Agent;
        var grant = AgentProjectStructureAccessMetadata.Read(agent.ConfigurationJson);
        if (request.SourceId.Value == ProjectsAgentChatContextBuilder.WorkspaceSourceId &&
            agent is { IsTemplate: false, Status: AgentLifecycleStatus.Active, Permissions.CanUseTools: true } &&
            grant.CanRead && grant.CanCreateProjects &&
            (request.Revalidation is null || request.Revalidation.Authority.MutationAllowed)) {
            return ValueTask.FromResult(new AgentExecutionSourceAuthorityDecision(
                WorkspaceScopeDescriptor.Sandbox, true, true, AgentExecutionAuthorityPolicyVersions.Canonical) {
                AllowedOperations = ProjectPortfolioOperations.Creation
            });
        }

        return ValueTask.FromResult(new AgentExecutionSourceAuthorityDecision(
            WorkspaceScopeDescriptor.Sandbox,
            ReadAllowed: true,
            MutationAllowed: false,
            AgentExecutionAuthorityPolicyVersions.Canonical));
    }
}

public static class ProjectPortfolioOperations {
    public const string ListProjects = "project_structure_projects_list";
    public const string CreateProject = "project_structure_project_create";
    public const string GetDefinition = "project_structure_project_definition_get";
    public const string GetHierarchy = "project_structure_hierarchy_get";
    public const string Read = "project_structure_read";
    public const string Checklist = "project_structure_checklist";
    public const string Dependencies = "project_structure_dependencies_query";

    internal static IReadOnlyList<string> Creation { get; } = Array.AsReadOnly<string>(
        [ListProjects, GetDefinition, GetHierarchy, Read, Checklist, Dependencies, CreateProject]);
}
