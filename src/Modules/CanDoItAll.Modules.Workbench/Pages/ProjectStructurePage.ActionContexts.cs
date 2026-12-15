using CanDoItAll.SharedKernel;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Projects.Pages.Components;
using CanDoItAll.Modules.Workbench.CanvasAdapters;
using CanDoItAll.Editing;
using CanDoItAll.Infrastructure.Editing;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Workbench.Pages;

public partial class ProjectStructurePage {
    private long actionNavigationRevision;
    private ProjectLifecyclePendingScope? displayedLifecycleScope;
    private long displayedRuntimeGeneration;
    private ProjectStructureAuthoringOpening? previewOpening;
    private readonly Queue<ProjectStructureAuthoringOutcome> authoringOutcomes = new();
    private readonly HashSet<Task> authoringOperations = [];

    internal IReadOnlyList<ProjectStructureAuthoringOutcome> AuthoringOutcomes => authoringOutcomes.ToArray();

    private sealed class ProjectStructureAuthoringOpening(ProjectStructureActionContext context, ProjectStructureNode node, Guid? id = null) {
        public Guid Id { get; } = id ?? Guid.NewGuid();
        public ProjectStructureActionContext Context { get; } = context;
        public ProjectStructureNode Node { get; } = node;
        public bool IsBusy { get; set; }
        public bool RequiresObservation { get; set; }
    }

    private bool IsCurrentAuthoring(ProjectStructureAuthoringOpening opening, ProjectStructureAuthoringOpening? current)
        => ReferenceEquals(opening, current) && IsCurrentAction(opening.Context);

    private async Task DispatchAuthoringDialogAsync(ProjectStructureAuthoringOpening? receiver,
        ProjectStructureAuthoringOpening? current, Func<Task> action) {
        if (receiver is null || !IsCurrentAuthoring(receiver, current)) {
            return;
        }
        await TrackAuthoringOperationAsync(action());
    }

    private async Task TrackAuthoringOperationAsync(Task operation) {
        authoringOperations.Add(operation);
        try {
            await operation;
        } finally {
            authoringOperations.Remove(operation);
        }
    }

    private async Task<T> TrackAuthoringOperationAsync<T>(Task<T> operation) {
        await TrackAuthoringOperationAsync((Task)operation);
        return await operation;
    }

    private static bool IsKnownGraphRejection(Exception failure)
        => failure is ArgumentException or InvalidDataException or UnauthorizedAccessException or ProjectWriteAdmissionRejectedException or
            ProjectStructureClipboardMutationInputException or ProjectStructureEditConflictException;

    private EditingObservation ObserveActionAccess()
        => new(ProjectCreateChanges, ProjectCreateUiAccess,
            new(ProjectCreateProjectChanges.Scope, EditingOwner.ProjectStructure), ProjectCreateObservationLogger, ProjectId);

    private async ValueTask AuthorizeActionAsync(ProjectStructureActionContext context, EditingObservation access,
        bool write, CancellationToken cancellationToken) {
        if (!IsCurrentAction(context)) {
            throw new UnauthorizedAccessException("The original Structure action is no longer current.");
        }
        await access.AuthorizeAsync(write, cancellationToken);
        if (write && MemberAccess is { } member) {
            await member.RequireAttachmentsAsync(cancellationToken);
        }
        await InsightsAdmissions.RequireCurrentAsync(context.Admission, cancellationToken);
        if (!IsCurrentAction(context)) {
            throw new UnauthorizedAccessException("The original Structure action changed while access was checked.");
        }
    }

    private void RecordCurrentAuthoringOutcome(ProjectStructureAuthoringOpening opening, ProjectStructureAuthoringOutcome outcome) {
        var current = IsCurrentAction(opening.Context);
        RecordAuthoringOutcome(opening, outcome, publish: current);
        if (current && outcome.Failure is not null) {
            var title = outcome.Kind switch {
                ProjectStructureAuthoringResultKind.Rejected => "Structure changes not saved",
                ProjectStructureAuthoringResultKind.Unconfirmed => "Structure outcome unconfirmed",
                _ => "Structure changes saved; refresh required"
            };
            NotificationService.Warning(title, outcome.Message);
        }
    }

    private async Task ApplyCanvasNodeChangesAsync(ProjectStructureActionContext context, IReadOnlyCollection<string> targets,
        Func<Func<CancellationToken, ValueTask>, Task<IReadOnlyList<ProjectStructureNode>>> write) {
        if (context.Surface.Nodes.FirstOrDefault(node => targets.Contains(node.Id)) is not { } first) {
            return;
        }
        var opening = new ProjectStructureAuthoringOpening(context, first);
        var outcome = new ProjectStructureAuthoringOutcome(opening.Id, Guid.NewGuid(), context.Admission,
            ProjectStructureAuthoringOperation.EditNode, ProjectStructureAuthoringResultKind.Rejected,
            "The Structure changes were not saved. Refresh the original project before trying again.") { SourceNodeId = first.Id };
        await using var access = ObserveActionAccess();
        IReadOnlyList<ProjectStructureNode> changed;
        try {
            await access.StartAsync(_ => Task.CompletedTask, () => Task.CompletedTask);
            await AuthorizeActionAsync(context, access, write: true, deferredCompletionCts.Token);
            changed = await write(token => AuthorizeActionAsync(context, access, write: true, token));
        } catch (Exception failure) when (failure is UnauthorizedAccessException or ProjectWriteAdmissionRejectedException or ProjectStructureEditConflictException) {
            RecordCurrentAuthoringOutcome(opening, outcome with { Failure = failure });
            return;
        } catch (Exception failure) {
            RecordCurrentAuthoringOutcome(opening, outcome with { Kind = ProjectStructureAuthoringResultKind.Unconfirmed, Failure = failure,
                Message = "The Structure change is unconfirmed. Observe the original project before repeating it." });
            return;
        }
        outcome = outcome with { Kind = ProjectStructureAuthoringResultKind.Committed,
            NodeIds = changed.Select(node => node.Id).ToArray(), Message = $"Updated {changed.Count} original node(s)." };
        RecordCurrentAuthoringOutcome(opening, outcome);
        if (!IsCurrentAction(context)) {
            return;
        }
        try {
            await AuthorizeActionAsync(context, access, write: false, deferredCompletionCts.Token);
            await ApplySurfaceNodeUpdatesAsync(changed);
        } catch (Exception failure) {
            RecordCurrentAuthoringOutcome(opening, outcome with { Kind = ProjectStructureAuthoringResultKind.PartialCommit, Failure = failure,
                Message = "The Structure changes were saved, but the view could not refresh. Reload the view; do not repeat the write." });
        }
    }

    private void ReportCanvasPreferenceFailure(ProjectStructureActionContext context, Exception failure) {
        Logger.LogWarning("Structure preference for original project {ProjectId}, lifetime {LifetimeId}; failure type {FailureType}.",
            context.Admission.ProjectId.ToString("N")[..8], context.Admission.LifetimeId.ToString("N")[..8], failure.GetType().Name);
        if (!IsCurrentAction(context)) {
            return;
        }
        var rejected = failure is UnauthorizedAccessException or ProjectWriteAdmissionRejectedException;
        var message = rejected ? "The canvas preferences were not saved because access changed. Refresh the original project before trying again."
            : "The canvas preference result is unconfirmed. Reload the original project before repeating it.";
        ReportActionResult(context, message, "warn");
        NotificationService.Warning(rejected ? "Structure changes not saved" : "Structure outcome unconfirmed", message);
    }

    private void ChangeAuthoringDialog(ProjectStructureAuthoringOpening? receiver,
        ProjectStructureAuthoringOpening? current, Action action) {
        if (receiver is not null && IsCurrentAuthoring(receiver, current)) {
            action();
        }
    }

    private bool TryBeginAuthoring(ProjectStructureAuthoringOpening opening, ProjectStructureAuthoringOpening? current) {
        if (!IsCurrentAuthoring(opening, current) || opening.IsBusy || opening.RequiresObservation) {
            return false;
        }
        opening.IsBusy = true;
        return true;
    }

    private void RecordAuthoringOutcome(ProjectStructureAuthoringOpening opening, ProjectStructureAuthoringOutcome outcome, bool publish = true) {
        authoringOutcomes.Enqueue(outcome);
        while (authoringOutcomes.Count > 16) {
            authoringOutcomes.Dequeue();
        }
        if (outcome.Failure is { } failure) {
            Logger.LogWarning("Structure {Operation} for project {ProjectId}, lifetime {LifetimeId}, opening {OpeningId}, submission {SubmissionId}: {Outcome}; failure type {FailureType}.",
                outcome.Operation, outcome.Project.ProjectId.ToString("N")[..8], outcome.Project.LifetimeId.ToString("N")[..8],
                outcome.OpeningId, outcome.SubmissionId, outcome.Kind, failure.GetType().Name);
        }
        if (publish && !deferredCompletionCts.IsCancellationRequested && ReferenceEquals(opening.Context.Actor, InsightsAuthentication) &&
            surface?.ExpectedProjectAdmission?.DatabaseProfileId == outcome.Project.DatabaseProfileId) {
            ReportActionResult(opening.Context, outcome.Message,
                outcome.Kind == ProjectStructureAuthoringResultKind.Committed ? "mint" : "warn");
        }
    }

    private Task RenderAuthoringOutcomeAsync()
        => deferredCompletionCts.IsCancellationRequested ? Task.CompletedTask : InvokeAsync(StateHasChanged);

    private void RetireInactiveAuthoring() {
        if (fileBrowserContext is { } files && !IsCurrentAction(files)) {
            RetireFileBrowserOpening();
        }
        if (workflowAddOpening is { } workflowAdd && !IsCurrentAction(workflowAdd.Context)) {
            CloseWorkflowAddDialog();
        }
        if (workflowStartOpening is { } workflowStart && !IsCurrentAction(workflowStart.Context)) {
            CloseWorkflowStartDialog();
        }
        RetireImageAuthorities();
        if (runtimePreviewWait is { } wait && !IsCurrentRuntimeObservation(wait)) {
            CancelRuntimePreviewWait();
        }
        if (quickActionDialog?.Context is { } quick && (!IsCurrentAction(quick) || !HasOriginalContentAuthority(quick))) {
            CloseQuickActionDialog();
        }
        if (webPreviewDialog?.Context is { } web && (!IsCurrentAction(web) || !HasOriginalContentAuthority(web))) {
            CloseWebPreviewDialog();
        }
        if (secretSession is { IsCurrent: false }) {
            CloseSecretReferenceDialog();
        }
        if (partySession is { IsCurrent: false }) {
            RetirePartySession();
        }
        if (mermaidOpening is { } mermaid && !IsCurrentAction(mermaid.Context)) {
            CloseMermaidViewer();
        }
        if (summaryOpening is { } summary && !IsCurrentAction(summary.Context)) {
            CloseSummary();
        }
        if (transcriptOpening is { } transcript && !IsCurrentAction(transcript.Context)) {
            CancelTranscriptAction();
        }
        if (textAssetOpening is { } text && !IsCurrentAction(text.Context)) {
            textAssetOpening = null;
        }
        foreach (var retired in composerOpenings.Where(entry => !IsCurrentAction(entry.Value.Ownership.Context)).Select(entry => entry.Key).ToArray()) {
            RetireNodeSession(composerOpenings[retired].Session);
            composerOpenings.Remove(retired);
        }
        if (composerOpening is { } composer && !IsCurrentAction(composer.Ownership.Context)) {
            RetireNodeSession(composer.Session);
            composerOpening = null;
        }
        if (hierarchyOpening is { } hierarchy && !IsCurrentAction(hierarchy.Context)) {
            CloseProjectHierarchyDialog();
        }
        if (blockOpening is { } block && !IsCurrentAction(block.Context)) {
            CloseBlockMutationDialog();
        }
        if (transferOpening is { } transfer && !IsCurrentAction(transfer.Context)) {
            CloseSubprojectTransferDialog();
        }
        if (projectCreateOpening is { } creation && (!IsCurrentAction(creation.Context) || !ReferenceEquals(projectCreateParentOpening, hierarchyOpening))) {
            RetireProjectCreateSession();
            projectCreateOpening = null;
            projectHierarchyDialogBeforeCreate = null;
            showProjectCreateModal = false;
        }
    }

    private async Task<bool> RefreshAuthoringSurfaceAsync(ProjectStructureAuthoringOpening opening,
        ProjectStructureAuthoringOutcome outcome, string selection, Func<bool> canPublish) {
        var published = false;
        try {
            await ReloadSurfaceAsync(selection, () => IsCurrentAction(opening.Context) && canPublish(), () => published = true);
            return published && IsCurrentAction(opening.Context) && canPublish();
        } catch (Exception exception) {
            RecordAuthoringOutcome(opening, outcome with {
                Message = $"{outcome.Message} The accepted change could not be refreshed. Reload the original project; do not repeat the write.",
                Failure = exception
            }, IsCurrentAction(opening.Context) && canPublish());
            return false;
        }
    }

    internal sealed record ProjectStructureActionContext(
        ProjectStructureSurface Surface,
        ProjectWriteAdmission Admission,
        long NavigationRevision,
        Task<Microsoft.AspNetCore.Components.Authorization.AuthenticationState>? Actor) {
        public long RuntimeGeneration { get; init; }
        public required ProjectLifecyclePendingScope LifecycleScope { get; init; }
    }

    private ProjectStructureActionContext CaptureActionContext() {
        var displayed = surface ?? throw new InvalidOperationException("The project surface is no longer available. Reload it before continuing.");
        var admission = displayed.ExpectedProjectAdmission
            ?? throw new InvalidOperationException("The original project lifetime is unavailable. Reload the project before continuing.");
        return new(displayed, admission, actionNavigationRevision, InsightsAuthentication) {
            RuntimeGeneration = displayedRuntimeGeneration,
            LifecycleScope = displayedLifecycleScope
                ?? throw new InvalidOperationException("The original dataset is unavailable. Reload the project before continuing.")
        };
    }

    private ProjectStructureActionContext? CaptureActionContext(string actionId, ProjectStructureNode? node) {
        var retainsTarget = actionId is ProjectStructureActionCatalogAdapter.SummaryActionId or "export-image" or "transcript:create" or "transcript:summarize"
            or "transcript:find-my-tasks" or "transcript:find-others-deliveries" ||
            (actionId == ProjectStructureActionCatalogAdapter.EditActionId && node?.ObjectType == ProjectObjectType.SecretReference);
        return retainsTarget ? CaptureActionContext() : null;
    }

    private bool IsCurrentAction(ProjectStructureActionContext context)
        => IsDisplayedAction(context) &&
           context.RuntimeGeneration == ContentDatabase.Generation &&
           context.LifecycleScope.DatabaseProfileId == ContentDatabase.Profile.Profile.Id;

    private bool IsDisplayedAction(ProjectStructureActionContext context)
        => !deferredCompletionCts.IsCancellationRequested &&
           context.NavigationRevision == actionNavigationRevision &&
           context.RuntimeGeneration == displayedRuntimeGeneration &&
           context.LifecycleScope == displayedLifecycleScope &&
           ReferenceEquals(context.Actor, InsightsAuthentication) &&
           ProjectId == context.Surface.ProjectId &&
           surface?.ExpectedProjectAdmission == context.Admission;

    private string ReportActionResult(ProjectStructureActionContext context, string message, string tone = "mint") {
        var feedback = IsCurrentAction(context)
            ? message
            : $"{message} Original project: {context.Surface.ProjectName} ({context.Surface.ProjectId:D}).";
        workflowFeedback = feedback;
        workflowFeedbackTone = tone;
        return feedback;
    }

    private string ReportActionFailure(ProjectStructureActionContext context, Exception exception, string? completed = null) {
        Logger.LogWarning(exception, "Structure action for original project {ProjectId} did not finish.", context.Surface.ProjectId);
        return ReportActionResult(context,
            completed is null ? exception.Message : $"{completed} The remaining action did not finish: {exception.Message}",
            "warn");
    }

    private async Task RefreshCreatedActionAsync(ProjectStructureActionContext context, ProjectStructureNode created) {
        if (IsCurrentAction(context)) {
            await ReloadSurfaceAsync(created.Id);
        }
    }

}
