using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Workbench;

public sealed class ProjectStructureTaskCreationService(
    ProjectStructureAgentService agentService,
    ProjectStructureTaskResourceService resourceService,
    ProjectStructureGanttRowOrderService rowOrderService,
    ProjectWorkbenchService projectWorkbenchService,
    ProjectStructureTaskEstimateRefreshService estimateRefreshService,
    ILogger<ProjectStructureTaskCreationService> logger)
{
    private const string BacklogSubtype = "backlog";
    private const string MainBacklogTitle = "Main";
    private const int MaximumTaskTitleLength = 200;
    private const string TaskSubtype = "task";

    public Task<ProjectStructureTaskCreateResult> CreateFromPlanAsync(ProjectStructureTaskCreateRequest plan, string notes,
        ProjectStructureAgentContext owner, ProjectStructureMemberAccess? member, IReadOnlyList<ProjectStructureTaskResourceOption> options,
        Func<CancellationToken, ValueTask> authorizeCommit, CancellationToken token) {
        var project = plan.ExpectedProjectAdmission ?? throw new UnauthorizedAccessException();
        if (member is not null && member.Project != project) {
            throw new UnauthorizedAccessException();
        }
        var request = new ProjectAgentTaskInput(plan.Title, plan.StartUtc, plan.EndUtc, plan.AfterTaskNodeId,
            plan.Resource, plan.Estimate, notes).ToRequest() with { ExpectedProjectAdmission = project };
        async ValueTask AuthorizeAsync(CancellationToken current) {
            await authorizeCommit(current);
            await ProjectStructureMemberAccess.RequireTargetsAsync(member, options, request.Resource, null, current);
        }
        return CreateAsync(project.ProjectId, request, owner with { RestrictResourcePricing = member is not null }, token, AuthorizeAsync);
    }

    public async Task<ProjectStructureTaskCreateResult> CreateAsync(
        Guid projectId,
        ProjectStructureTaskCreateRequest request,
        ProjectStructureAgentContext agent,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(agent);
        var expected = ProjectAssignmentAdmission.Require(projectId, request.ExpectedProjectAdmission);
        if (agent.ExpectedProjectAdmission != expected) {
            throw new InvalidOperationException("Task creation requires the captured native mutation context.");
        }
        var normalizedRequest = ValidateAndNormalize(projectId, request);
        if (authorizeCommit is not null) {
            await authorizeCommit(cancellationToken);
        }

        return await rowOrderService.RunProjectMutationAsync(
            projectId,
            agent,
            "create-gantt-task",
            innerCancellationToken => CreateCoreAsync(projectId, normalizedRequest, agent, innerCancellationToken, authorizeCommit),
            cancellationToken);
    }

    private async Task<ProjectStructureTaskCreateResult> CreateCoreAsync(
        Guid projectId,
        ProjectStructureTaskCreateRequest request,
        ProjectStructureAgentContext agent,
        CancellationToken cancellationToken,
        Func<CancellationToken, ValueTask>? authorizeCommit)
    {
        var pricing = await estimateRefreshService.RefreshAsync(
            projectId,
            ProjectTaskExecutionState.NotStarted,
            ProjectStructureTaskEstimateRefreshService.PricingResource(agent, request.Resource),
            request.Estimate ?? ProjectTaskEstimate.Empty(),
            ProjectStructureTaskMissingResourcePricingPolicy.PreserveManualEstimate,
            cancellationToken);
        if (authorizeCommit is not null) {
            await authorizeCommit(cancellationToken);
        }
        var backlog = await EnsureMainBacklogAsync(projectId, agent, cancellationToken, authorizeCommit);
        var metadata = new ProjectObjectMetadataEnvelope
        {
            WorkItem = new ProjectWorkItemMetadata
            {
                WorkItemKind = ProjectWorkItemKind.Task,
                ExecutionState = ProjectTaskExecutionState.NotStarted,
                Description = request.Title,
                ExpectedEffortHours = pricing.Estimate.ExpectedEffortHours,
                ExpectedEffortUnit = pricing.Estimate.ExpectedEffortUnit,
                ExpectedCostAmount = pricing.Estimate.ExpectedCostAmount,
                ExpectedCostCurrencyCode = pricing.Estimate.ExpectedCostCurrencyCode,
                ExpectedCostBasis = pricing.CalculatedCostBasis
            }
        };
        var task = await agentService.CreateCanonicalTaskNodeAsync(
            projectId,
            new ProjectStructureNodeCreateInput(
                ProjectObjectType.WorkItem,
                request.Title,
                "Task",
                request.InitialDetails?.Notes ?? string.Empty,
                backlog.Id,
                StartUtc: request.StartUtc,
                EndUtc: request.EndUtc,
                ObjectSubtype: TaskSubtype,
                MetadataJson: ProjectObjectMetadataSerializer.Serialize(metadata),
                DurationSeconds: Math.Max(
                    1,
                    checked((int)Math.Round(request.Duration.TotalSeconds, MidpointRounding.AwayFromZero)))),
            agent,
            cancellationToken, authorizeCommit, request.InitialDetails);

        ProjectStructureTaskResourceAttachment? attachment = null;
        if (request.Resource is not null)
        {
            try
            {
                attachment = await resourceService.AttachAsync(
                    projectId,
                    task.Id,
                    request.Resource,
                    workflowInputSettings: null,
                    agent,
                    cancellationToken, authorizeCommit);
            }
            catch (OperationCanceledException failure) when (cancellationToken.IsCancellationRequested)
            {
                throw await CompensateCancellationAsync(
                    projectId,
                    task,
                    ProjectStructureTaskCreationFailureStage.ResourceAttachment,
                    agent, failure, attachment);
            }
            catch (Exception failure)
            {
                throw await CompensateAsync(
                    projectId,
                    task,
                    ProjectStructureTaskCreationFailureStage.ResourceAttachment,
                    failure,
                    agent);
            }
        }

        try
        {
            await rowOrderService.InsertWithinProjectMutationAsync(
                projectId,
                task.Id,
                request.AfterTaskNodeId,
                cancellationToken, agent, authorizeCommit);
        }
        catch (OperationCanceledException failure) when (cancellationToken.IsCancellationRequested)
        {
            throw await CompensateCancellationAsync(
                projectId,
                task,
                ProjectStructureTaskCreationFailureStage.RowOrdering,
                agent, failure, attachment);
        }
        catch (Exception failure)
        {
            throw await CompensateAsync(
                projectId,
                task,
                ProjectStructureTaskCreationFailureStage.RowOrdering,
                failure,
                agent, attachment);
        }

        return new ProjectStructureTaskCreateResult(task.Id, backlog.Id, request.Resource, pricing) {
            ResourceNodeId = attachment?.CreatedNodeId,
            ResourceLinkTargetNodeId = attachment?.LinkTargetNodeId
        };
    }

    private async Task<ProjectStructureNodeSummary> EnsureMainBacklogAsync(
        Guid projectId,
        ProjectStructureAgentContext agent,
        CancellationToken cancellationToken,
        Func<CancellationToken, ValueTask>? authorizeCommit)
    {
        var surface = await projectWorkbenchService.GetStructureAsync(projectId, cancellationToken);
        var rootNodeId = ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(projectId);
        var existing = surface.Nodes.FirstOrDefault(node =>
            !node.IsSystemManaged &&
            string.Equals(node.ParentId, rootNodeId, StringComparison.Ordinal) &&
            node.ObjectType == ProjectObjectType.ProjectBlock &&
            string.Equals(node.ObjectSubtype, BacklogSubtype, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(node.Title, MainBacklogTitle, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return ProjectStructureAgentService.MapNodeSummaryForInternalUse(existing);
        }

        return await agentService.CreateNodeAsync(
            projectId,
            new ProjectStructureNodeCreateInput(
                ProjectObjectType.ProjectBlock,
                MainBacklogTitle,
                "Unsorted tasks",
                "Tasks created from the Gantt projection before they are organized in the project structure.",
                rootNodeId,
                ObjectSubtype: BacklogSubtype,
                MetadataJson: ProjectObjectMetadataSerializer.Serialize(new ProjectObjectMetadataEnvelope
                {
                    ProjectBlock = new ProjectBlockMetadata()
                })),
            agent,
            cancellationToken, authorizeCommit);
    }

    private async Task<ProjectStructureTaskCreationException> CompensateAsync(
        Guid projectId,
        ProjectStructureNodeSummary createdTask,
        ProjectStructureTaskCreationFailureStage stage,
        Exception failure,
        ProjectStructureAgentContext agent,
        ProjectStructureTaskResourceAttachment? attachment = null)
    {
        var taskNodeId = createdTask.Id;
        logger.LogWarning(
            "Gantt task creation failed. ProjectId={ProjectId} TaskNodeId={TaskNodeId} Stage={Stage} FailureType={FailureType}",
            Mask(projectId.ToString("N")), Mask(taskNodeId), stage, failure.GetType().Name);

        var compensationFailure = await TryRemoveCreatedTaskAsync(projectId, createdTask, agent);
        LogCompensationFailure(projectId, taskNodeId, stage, compensationFailure);

        return new ProjectStructureTaskCreationException(
            stage,
            taskNodeId,
            compensationFailure is null,
            failure,
            compensationFailure) {
            ResourceNodeId = attachment?.CreatedNodeId,
            ResourceLinkTargetNodeId = attachment?.LinkTargetNodeId
        };
    }

    private async Task<OperationCanceledException> CompensateCancellationAsync(
        Guid projectId,
        ProjectStructureNodeSummary createdTask,
        ProjectStructureTaskCreationFailureStage stage,
        ProjectStructureAgentContext agent,
        OperationCanceledException failure,
        ProjectStructureTaskResourceAttachment? attachment)
    {
        var taskNodeId = createdTask.Id;
        logger.LogInformation(
            "Gantt task creation was canceled. Removing the partially created task. ProjectId={ProjectId} TaskNodeId={TaskNodeId} Stage={Stage}",
            projectId,
            taskNodeId,
            stage);

        var compensationFailure = await TryRemoveCreatedTaskAsync(projectId, createdTask, agent);
        LogCompensationFailure(projectId, taskNodeId, stage, compensationFailure);
        var outcome = new ProjectStructureTaskCreationException(stage, taskNodeId, compensationFailure is null, failure, compensationFailure) {
            ResourceNodeId = attachment?.CreatedNodeId,
            ResourceLinkTargetNodeId = attachment?.LinkTargetNodeId
        };
        return new OperationCanceledException(outcome.Message, outcome, failure.CancellationToken);
    }

    private async Task<Exception?> TryRemoveCreatedTaskAsync(
        Guid projectId,
        ProjectStructureNodeSummary createdTask,
        ProjectStructureAgentContext agent)
    {
        var taskNodeId = createdTask.Id;
        try
        {
            var origin = ProjectStructureGraphStateGuard.CaptureForCreatedNodeCleanup(
                await projectWorkbenchService.GetStructureAsync(projectId, CancellationToken.None), createdTask.ExpectedState);
            var deletedCount = await projectWorkbenchService.DeleteObjectAsync(
                projectId, taskNodeId, CancellationToken.None, agent with { ExpectedGraph = origin });
            if (deletedCount == 0)
            {
                return new InvalidOperationException(
                    $"Compensation did not find task '{taskNodeId}' in project '{projectId:D}'.");
            }
        }
        catch (Exception exception)
        {
            return exception;
        }

        return null;
    }

    private void LogCompensationFailure(
        Guid projectId,
        string taskNodeId,
        ProjectStructureTaskCreationFailureStage stage,
        Exception? compensationFailure)
    {
        if (compensationFailure is null)
        {
            return;
        }

        logger.LogError(
            "Gantt task creation compensation failed. ProjectId={ProjectId} TaskNodeId={TaskNodeId} Stage={Stage} FailureType={FailureType}",
            Mask(projectId.ToString("N")), Mask(taskNodeId), stage, compensationFailure.GetType().Name);
    }

    private static string Mask(string value) => value.Length <= 12 ? value : $"{value[..6]}...{value[^4..]}";

    private static ProjectStructureTaskCreateRequest ValidateAndNormalize(
        Guid projectId,
        ProjectStructureTaskCreateRequest request)
    {
        if (projectId == Guid.Empty)
        {
            throw InvalidTaskRequest("ProjectIdRequired", "A project id is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Title))
        {
            throw InvalidTaskRequest("TaskTitleRequired", "A task title is required.");
        }

        var title = request.Title.Trim();
        if (title.Length > MaximumTaskTitleLength)
        {
            throw InvalidTaskRequest("TaskTitleTooLong",
                $"Task title cannot exceed {MaximumTaskTitleLength} characters.");
        }

        if (request.StartUtc == default || request.EndUtc == default)
        {
            throw InvalidTaskRequest("TaskDatesRequired", "Task start and end dates are required.");
        }

        var startUtc = request.StartUtc.ToUniversalTime();
        var endUtc = request.EndUtc.ToUniversalTime();
        if (endUtc <= startUtc)
        {
            throw InvalidTaskRequest("TaskDateRangeInvalid", "Task end must be later than task start.");
        }

        var durationSeconds = (endUtc - startUtc).TotalSeconds;
        if (durationSeconds > int.MaxValue)
        {
            throw InvalidTaskRequest("TaskDurationTooLong",
                $"Task duration cannot exceed {int.MaxValue} seconds.");
        }

        if (request.Resource is not null)
        {
            ProjectStructureTaskResourceSelectionPolicy.Validate(request.Resource);
        }

        var estimate = NormalizeEstimate(request.Estimate);

        return request with
        {
            Title = title,
            StartUtc = startUtc,
            EndUtc = endUtc,
            AfterTaskNodeId = string.IsNullOrWhiteSpace(request.AfterTaskNodeId)
                ? null
                : request.AfterTaskNodeId.Trim(),
            Estimate = estimate
        };
    }

    private static ProjectTaskEstimate? NormalizeEstimate(ProjectTaskEstimate? estimate)
    {
        if (estimate is null)
        {
            return null;
        }

        try
        {
            return ProjectTaskEstimatePolicy.ValidateAndNormalize(estimate);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or OverflowException)
        {
            throw InvalidTaskRequest("TaskEstimateInvalid",
                exception.Message);
        }
    }

    // Task requests are validated before the task, its backlog, or its resource are written.
    private static ProjectStructureAgentException InvalidTaskRequest(string errorCode, string message)
        => ProjectStructureAgentException.CreateAgentVisible(
            400,
            errorCode,
            message,
            canRetryWithCorrectedInput: true,
            effectState: AgentToolEffectState.None);
}
