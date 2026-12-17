using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Modules.Projects;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Modules.Processes;

public interface IProcessWorkspaceProjectionClient
{
    IProcessWorkspaceProjectionClient WithUiAuthority(ProcessAuthoringUiAuthority authority)
        => throw new NotSupportedException("This client does not support native UI authoring authority.");
    Task<ProcessAuthoringOutcome> RenameStepAsync(ProcessStepTitleChange change, CancellationToken token)
        => throw new NotSupportedException("This client does not support title-only step changes.");
    Task<ProcessAuthoringOperationStatus> GetAuthoringOperationAsync(ProcessAuthoringOperationQuery query, CancellationToken cancellationToken = default)
        => Task.FromResult(new ProcessAuthoringOperationStatus(ProcessAuthoringOperationState.Unavailable, null));
    Task<ProcessWorkspaceShellProjection> GetShellAsync(
        ProcessWorkspaceShellRequest request,
        CancellationToken cancellationToken = default);

    Task<ProcessDefinitionCatalogCommandReceipt> FeedDefaultDefinitionsAsync(
        ProcessDefinitionFeedDefaultsCommand command,
        CancellationToken cancellationToken = default);

    Task<ProcessDefinitionEditorCommandResult> ExecuteDefinitionEditorCommandAsync(
        ProcessDefinitionEditorCommand command,
        CancellationToken cancellationToken = default);

    Task<ProcessDefinitionRoleEditorCommandResult> ExecuteDefinitionRoleEditorCommandAsync(
        ProcessDefinitionRoleEditorCommand command,
        CancellationToken cancellationToken = default);

    Task<ProcessDefinitionCanvasCommandResult> ExecuteDefinitionCanvasCommandAsync(
        ProcessDefinitionCanvasCommand command,
        CancellationToken cancellationToken = default);

    Task<ProcessDefinitionStepEditorCommandResult> ExecuteDefinitionStepEditorCommandAsync(
        ProcessDefinitionStepEditorCommand command,
        CancellationToken cancellationToken = default);

    Task<ProcessTemplateImportCommandResult> ExecuteTemplateImportCommandAsync(
        ProcessTemplateImportCommand command,
        CancellationToken cancellationToken = default);

    Task<ProcessRuntimeOperatorActionResult> ExecuteRuntimeOperatorActionAsync(
        ProcessRuntimeOperatorActionCommand command,
        CancellationToken cancellationToken = default);

    Task<ProcessRuntimeRunCancellationResult> RequestRunCancellationAsync(
        ProcessRuntimeRunCancellationCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class ProcessWorkspaceProjectionClient(
    IServiceScopeFactory scopeFactory,
    ProjectWriteAdmissionService projectAdmissions) : IProcessWorkspaceProjectionClient
{
    private readonly ProcessAuthoringUiAuthority? uiAuthority;

    private ProcessWorkspaceProjectionClient(IServiceScopeFactory scopeFactory, ProjectWriteAdmissionService projectAdmissions,
        ProcessAuthoringUiAuthority authority) : this(scopeFactory, projectAdmissions) {
        uiAuthority = authority;
    }

    public IProcessWorkspaceProjectionClient WithUiAuthority(ProcessAuthoringUiAuthority authority)
        => new ProcessWorkspaceProjectionClient(scopeFactory, projectAdmissions, authority);

    private ValueTask RequireUiAsync(bool write, CancellationToken cancellationToken)
        => uiAuthority is { } authority ? authority.Authorize(write, cancellationToken) : ValueTask.CompletedTask;

    private IServiceScope CreateAuthoringScope() {
        var scope = scopeFactory.CreateScope();
        try {
            if (uiAuthority is { } authority) {
                scope.ServiceProvider.GetRequiredService<ProcessAuthoringAdmissionPolicy>().BindUiAuthority(authority);
            }
            return scope;
        } catch {
            scope.Dispose();
            throw;
        }
    }

    public async Task<ProcessAuthoringOutcome> RenameStepAsync(ProcessStepTitleChange change, CancellationToken token) {
        await RequireUiAsync(true, token);
        using var scope = CreateAuthoringScope();
        var result = await scope.ServiceProvider.GetRequiredService<ProcessAuthoringWorkspace>().RenameStepAsync(change, token);
        await RequireUiAsync(false, token);
        return result;
    }

    public async Task<ProcessAuthoringOperationStatus> GetAuthoringOperationAsync(ProcessAuthoringOperationQuery query, CancellationToken cancellationToken = default) {
        await RequireUiAsync(false, cancellationToken);
        using var scope = CreateAuthoringScope();
        var status = await scope.ServiceProvider.GetRequiredService<ProcessAuthoringWorkspace>().GetOperationAsync(query, cancellationToken);
        await RequireUiAsync(false, cancellationToken);
        return status;
    }
    public async Task<ProcessWorkspaceShellProjection> GetShellAsync(
        ProcessWorkspaceShellRequest request,
        CancellationToken cancellationToken = default)
    {
        var admission = request.Scope.ProjectId is { } projectId
            ? await projectAdmissions.CaptureAsync(projectId, cancellationToken)
                ?? throw new InvalidOperationException("The Process workspace project no longer exists.") : null;
        var binding = admission is null ? null : new ProcessProjectionProjectBinding(admission.DatabaseProfileId, admission.ProjectId, admission.LifetimeId);
        if (request.ProjectBinding != binding && request.RuntimeQuery is { } runtime) {
            request = request with {
                RuntimeQuery = runtime with { PreviouslyLoadedRuns = null, SelectedRunId = request.Selection.RunId, EventPage = 0 }
            };
        }
        request = request with { ProjectBinding = binding };
        using var scope = scopeFactory.CreateScope();
        var projection = await scope.ServiceProvider
            .GetRequiredService<ProcessWorkspaceShellProjectionService>()
            .GetShellAsync(request, cancellationToken)
            .ConfigureAwait(false);
        if (admission is not null) {
            await projectAdmissions.RequireCurrentAsync(admission, cancellationToken);
        }
        return projection with { ProjectBinding = binding };
    }

    public async Task<ProcessDefinitionCatalogCommandReceipt> FeedDefaultDefinitionsAsync(
        ProcessDefinitionFeedDefaultsCommand command,
        CancellationToken cancellationToken = default)
    {
        await RequireUiAsync(true, cancellationToken);
        using var scope = CreateAuthoringScope();
        var result = await scope.ServiceProvider
            .GetRequiredService<ProcessWorkspaceShellProjectionService>()
            .FeedDefaultDefinitionsAsync(command, cancellationToken)
            .ConfigureAwait(false);
        await RequireUiAsync(false, cancellationToken);
        return result;
    }

    public async Task<ProcessDefinitionEditorCommandResult> ExecuteDefinitionEditorCommandAsync(
        ProcessDefinitionEditorCommand command,
        CancellationToken cancellationToken = default)
    {
        await RequireUiAsync(true, cancellationToken);
        using var scope = CreateAuthoringScope();
        var result = await scope.ServiceProvider
            .GetRequiredService<ProcessWorkspaceShellProjectionService>()
            .ExecuteDefinitionEditorCommandAsync(command, cancellationToken)
            .ConfigureAwait(false);
        await RequireUiAsync(false, cancellationToken);
        return result;
    }

    public async Task<ProcessDefinitionRoleEditorCommandResult> ExecuteDefinitionRoleEditorCommandAsync(
        ProcessDefinitionRoleEditorCommand command,
        CancellationToken cancellationToken = default)
    {
        await RequireUiAsync(true, cancellationToken);
        using var scope = CreateAuthoringScope();
        var result = await scope.ServiceProvider
            .GetRequiredService<ProcessWorkspaceShellProjectionService>()
            .ExecuteDefinitionRoleEditorCommandAsync(command, cancellationToken)
            .ConfigureAwait(false);
        await RequireUiAsync(false, cancellationToken);
        return result;
    }

    public async Task<ProcessDefinitionCanvasCommandResult> ExecuteDefinitionCanvasCommandAsync(
        ProcessDefinitionCanvasCommand command,
        CancellationToken cancellationToken = default)
    {
        await RequireUiAsync(true, cancellationToken);
        using var scope = CreateAuthoringScope();
        var result = await scope.ServiceProvider.GetRequiredService<ProcessWorkspaceShellProjectionService>()
            .ExecuteDefinitionCanvasCommandAsync(command, cancellationToken).ConfigureAwait(false);
        await RequireUiAsync(false, cancellationToken);
        return result;
    }

    public async Task<ProcessDefinitionStepEditorCommandResult> ExecuteDefinitionStepEditorCommandAsync(
        ProcessDefinitionStepEditorCommand command,
        CancellationToken cancellationToken = default)
    {
        await RequireUiAsync(true, cancellationToken);
        using var scope = CreateAuthoringScope();
        var result = await scope.ServiceProvider
            .GetRequiredService<ProcessWorkspaceShellProjectionService>()
            .ExecuteDefinitionStepEditorCommandAsync(command, cancellationToken)
            .ConfigureAwait(false);
        await RequireUiAsync(false, cancellationToken);
        return result;
    }

    public async Task<ProcessTemplateImportCommandResult> ExecuteTemplateImportCommandAsync(
        ProcessTemplateImportCommand command,
        CancellationToken cancellationToken = default)
    {
        await RequireUiAsync(true, cancellationToken);
        using var scope = CreateAuthoringScope();
        var result = await scope.ServiceProvider
            .GetRequiredService<ProcessWorkspaceShellProjectionService>()
            .ExecuteTemplateImportCommandAsync(command, cancellationToken)
            .ConfigureAwait(false);
        await RequireUiAsync(false, cancellationToken);
        return result;
    }

    public async Task<ProcessRuntimeOperatorActionResult> ExecuteRuntimeOperatorActionAsync(
        ProcessRuntimeOperatorActionCommand command,
        CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        return await scope.ServiceProvider
            .GetRequiredService<ProcessRuntimeOperatorApplicationService>()
            .ExecuteAsync(command, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<ProcessRuntimeRunCancellationResult> RequestRunCancellationAsync(
        ProcessRuntimeRunCancellationCommand command,
        CancellationToken cancellationToken = default) {
        using var scope = scopeFactory.CreateScope();
        return await scope.ServiceProvider
            .GetRequiredService<ProcessRuntimeOperatorApplicationService>()
            .RequestCancellationAsync(command, cancellationToken)
            .ConfigureAwait(false);
    }
}
