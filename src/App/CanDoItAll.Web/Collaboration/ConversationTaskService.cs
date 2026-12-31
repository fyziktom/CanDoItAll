using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Infrastructure.Configuration;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Collaboration;

public sealed record ConversationTaskDetails(string Notes, ProjectStructureTaskResourceSelection? Resource, ProjectTaskEstimate? Estimate);

public sealed record ConversationTaskOptions(ProjectWriteAdmission Project, string CurrencyCode, IReadOnlyList<ProjectStructureTaskResourceOption> Resources);

public interface IConversationTaskActions {
    Task<ConversationTaskOptions> OptionsAsync(Guid projectId, Guid lifetimeId, CancellationToken token);
    Task<ConversationTaskResult> CreateAsync(ConversationTaskRequest request, CancellationToken token = default,
        ConversationTaskDetails? details = null);
}

internal sealed class ConversationTaskService(
    ConversationTaskOperations operations,
    ISharedProjectSession session,
    SharedProjectPortfolio projects,
    SharedProjectStructure structure,
    ProjectStructureTaskCreationService tasks,
    ProjectStructureTaskResourceService resources,
    ICurrencyFormatter currency,
    SharedStructureReader? shared = null) : IConversationTaskActions {
    internal static async ValueTask RequireAuthorAsync(ISharedProjectSession session, Guid userId, CancellationToken token) {
        if (session is PersonalConversationAccounts local) {
            if ((await local.RequireCurrentAsync(token)).UserId == userId) {
                return;
            }
        } else if (await session.RequireCurrentAsync(token) is SharedProjectActor.Member member && member.AccountId == userId) {
            return;
        }
        throw new UnauthorizedAccessException();
    }

    private async Task<ProjectWriteAdmission> RequireProjectAsync(Guid projectId, Guid lifetimeId, CancellationToken token) {
        var project = (await structure.ReadAsync(projectId, token)).Project;
        if (project.ProjectId != projectId || project.LifetimeId != lifetimeId) {
            throw new ConversationRejectedException("This project changed. Reopen it before planning a task.");
        }
        await projects.RequireStructureAsync(project, write: true, token);
        await structure.RequireScheduleAsync(project, write: true, token);
        return project;
    }

    private async Task<ProjectStructureMemberAccess?> AccessAsync(ProjectWriteAdmission project, CancellationToken token) {
        if (session is PersonalConversationAccounts) {
            return null;
        }
        var member = await (shared ?? throw new UnauthorizedAccessException()).ObserveAsync(project.ProjectId, null, token);
        await member.RequireScheduleAsync(project, true, token);
        return member;
    }

    public async Task<ConversationTaskOptions> OptionsAsync(Guid projectId, Guid lifetimeId, CancellationToken token) {
        var project = await RequireProjectAsync(projectId, lifetimeId, token);
        var member = await AccessAsync(project, token);
        var options = await resources.ListOptionsAsync(projectId, token, member);
        await projects.RequireStructureAsync(project, write: true, token);
        return new(project, currency.CurrencyCode, options);
    }

    public async Task<ConversationTaskResult> CreateAsync(ConversationTaskRequest request, CancellationToken token = default,
        ConversationTaskDetails? details = null) {
        var project = await RequireProjectAsync(request.ProjectId, request.LifetimeId, token);
        var member = await AccessAsync(project, token);
        if (details is not null) {
            if (details.Notes.Length > 2000 || details.Notes.Contains('\0')) {
                throw new ConversationRejectedException("Limit the task notes to 2,000 characters.");
            }
            request = request with { DetailsHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(details))) };
        }
        return await operations.CreateAsync(request, new Destination(request, project, session, projects, structure, tasks,
            resources, member, details), token);
    }

    private sealed class Destination(ConversationTaskRequest request, ProjectWriteAdmission project,
        ISharedProjectSession session, SharedProjectPortfolio projects, SharedProjectStructure structure,
        ProjectStructureTaskCreationService tasks, ProjectStructureTaskResourceService resources,
        ProjectStructureMemberAccess? member, ConversationTaskDetails? details) : IConversationTaskDestination {
        public async ValueTask AuthorizeAsync(Guid userId, CancellationToken token) {
            await RequireAuthorAsync(session, userId, token);
            await projects.RequireStructureAsync(project, write: true, token);
            await structure.RequireScheduleAsync(project, write: true, token);
        }

        public async Task<string> CreateAsync(ConversationPerson actor, Func<CancellationToken, ValueTask> authorizeCommit,
            CancellationToken token) {
            var owner = new ProjectStructureAgentContext($"account:{actor.UserId:N}", actor.DisplayName, string.Empty,
                string.Empty, string.Empty, request.OperationId.ToString("N")) { ExpectedProjectAdmission = project };
            var start = request.StartUtc.ToUniversalTime();
            IReadOnlyList<ProjectStructureTaskResourceOption> options = [];
            if (details?.Resource is { } resource) {
                options = await resources.ListOptionsAsync(project.ProjectId, token, member);
                if (!options.Any(row => row.Kind == resource.Kind && row.ResourceId == resource.ResourceId && row.VersionId == resource.VersionId)) {
                    throw new UnauthorizedAccessException();
                }
            }
            var command = new ProjectStructureTaskCreateRequest(request.Title.Trim(), start, start.Add(request.Duration),
                Resource: details?.Resource, Estimate: details?.Estimate) {
                ExpectedProjectAdmission = project
            };
            var result = await tasks.CreateFromPlanAsync(command, details?.Notes ?? string.Empty, owner, member, options, authorizeCommit, token);
            return result.TaskNodeId;
        }

        public async Task<Guid?> ResolveAsync(string taskNodeId, CancellationToken token) {
            var graph = await structure.ReadAsync(project.ProjectId, token);
            if (graph.Project != project) {
                throw new UnauthorizedAccessException();
            }
            return graph.Nodes.SingleOrDefault(node => node.Id == taskNodeId && node.Kind == ProjectObjectType.WorkItem)?.RecordId;
        }
    }
}
