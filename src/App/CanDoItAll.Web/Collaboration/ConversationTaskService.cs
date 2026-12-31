using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Collaboration;

public interface IConversationTaskActions {
    Task<ConversationTaskResult> CreateAsync(ConversationTaskRequest request, CancellationToken token = default);
}

public sealed class ConversationTaskService(
    ConversationTaskOperations operations,
    ISharedProjectSession session,
    SharedProjectPortfolio projects,
    SharedProjectStructure structure,
    ProjectStructureTaskCreationService tasks) : IConversationTaskActions {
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

    public async Task<ConversationTaskResult> CreateAsync(ConversationTaskRequest request, CancellationToken token = default) {
        var graph = await structure.ReadAsync(request.ProjectId, token);
        if (graph.Project.ProjectId != request.ProjectId || graph.Project.LifetimeId != request.LifetimeId) {
            throw new ConversationRejectedException("This project changed. Reopen it before planning a task.");
        }
        return await operations.CreateAsync(request, new Destination(request, graph.Project, session, projects, structure, tasks), token);
    }

    private sealed class Destination(ConversationTaskRequest request, ProjectWriteAdmission project,
        ISharedProjectSession session, SharedProjectPortfolio projects, SharedProjectStructure structure,
        ProjectStructureTaskCreationService tasks) : IConversationTaskDestination {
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
            var command = new ProjectStructureTaskCreateRequest(request.Title.Trim(), start, start.Add(request.Duration)) {
                ExpectedProjectAdmission = project
            };
            var result = await tasks.CreateAsync(project.ProjectId, command, owner, token, authorizeCommit);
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
