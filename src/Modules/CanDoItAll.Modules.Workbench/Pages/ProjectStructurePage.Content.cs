using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;
using CanDoItAll.Workbench.Content.UI.Analysis;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Workbench.Pages;

public partial class ProjectStructurePage {
    [Inject] private CanDoItAll.Infrastructure.ControlPlane.ICanonicalRuntimeDatabase ContentDatabase { get; set; } = default!;
    [Inject] private IPromptFirewall TranscriptFirewall { get; set; } = default!;
    private ProjectStructureAuthoringOpening? summaryOpening;
    private ProjectStructureAuthoringOpening? transcriptOpening;
    private readonly Dictionary<(ProjectWriteAdmission Project, string Node, ProjectStructureAuthoringOperation Action), ProjectStructureAuthoringOpening> contentActions = [];

    private async Task OpenSummaryAsync(string? nodeId = null, ProjectStructureActionContext? capturedContext = null) {
        var context = capturedContext ?? CaptureActionContext();
        var node = context.Surface.Nodes.FirstOrDefault(node => node.Id == (nodeId ?? selectedNode?.Id));
        if (!IsCurrentAction(context) || node is null) {
            return;
        }
        var member = MemberAccess;
        if (member is not null) {
            try {
                await member.RequireSummaryAsync(context.Admission, deferredCompletionCts.Token);
                await member.RequireAttachmentsAsync(deferredCompletionCts.Token);
            } catch (Exception failure) when (failure is UnauthorizedAccessException or ProjectWriteAdmissionRejectedException) {
                ReportActionResult(context, "Access to this summary changed. Reopen the project.", "warn");
                return;
            }
            if (!IsCurrentAction(context) || !ReferenceEquals(member, MemberAccess) || !member.Active) {
                return;
            }
        }
        summaryOpening = new(context, node);
        summaryDialog = new(node.Id, node.Title, ProjectStructureSummaryBuilder.Build(context.Surface, node)) {
            OpeningId = summaryOpening.Id,
            EditableNodeIds = member is null ? null : context.Surface.Nodes
                .Where(item => member.AllowsSummaryChange(ProjectStructureAuthoringOperation.SummaryStatus, item))
                .Select(item => item.Id).ToHashSet(StringComparer.Ordinal),
            CanExportWorkbook = member?.AllowsSummaryChange(ProjectStructureAuthoringOperation.ExportWorkbook) ?? true,
            CanExportGantt = member?.AllowsSummaryChange(ProjectStructureAuthoringOperation.ExportGantt) ?? true
        };
        await InvokeAsync(StateHasChanged);
    }

    private void CloseSummary() {
        summaryOpening = null;
        summaryDialog = null;
    }

    private Task ChangeSummaryStatusAsync(string nodeId, ChangeEventArgs args)
        => RunSummaryActionAsync(summaryOpening, summaryDialog, ProjectStructureAuthoringOperation.SummaryStatus, nodeId, args.Value?.ToString());

    private async Task RunSummaryActionAsync(ProjectStructureAuthoringOpening? opening, ProjectStructureSummaryDialogState? snapshot,
        ProjectStructureAuthoringOperation action, string? nodeId = null, string? status = null) {
        if (opening is null || snapshot is null || snapshot.OpeningId != opening.Id || !TryBeginAuthoring(opening, summaryOpening)) {
            return;
        }
        var context = opening.Context;
        var anchor = DateOnly.FromDateTime(DateTime.UtcNow);
        var outcome = NewContentOutcome(opening, action);
        var invoked = false;
        summaryDialog = summaryDialog! with { IsBusy = true, Message = string.Empty };
        await using var access = ObserveActionAccess();
        var member = MemberAccess;
        var row = action == ProjectStructureAuthoringOperation.SummaryStatus
            ? context.Surface.Nodes.FirstOrDefault(node => node.Id == nodeId)
            : null;
        async ValueTask AuthorizeSummaryAsync(CancellationToken token) {
            if (member is not null) {
                await member.RequireSummaryChangeAsync(context.Admission, action, row, token);
            }
            if (!ReferenceEquals(member, MemberAccess)) {
                throw new UnauthorizedAccessException();
            }
            await AuthorizeActionAsync(context, access, write: true, token);
        }
        try {
            await access.StartAsync(_ => Task.CompletedTask, () => Task.CompletedTask);
            await AuthorizeSummaryAsync(deferredCompletionCts.Token);
            if (action == ProjectStructureAuthoringOperation.SummaryStatus) {
                if (row is null || !snapshot.Summary.Rows.Any(item => item.NodeId == row.Id) || !SummaryStatusOptions.Contains(status)) {
                    throw new ArgumentException("The original summary row or status is unavailable.");
                }
                if (snapshot.EditableNodeIds?.Contains(row.Id) == false) {
                    throw new UnauthorizedAccessException();
                }
                invoked = true;
                var accepted = await ProjectWorkbenchService.UpdateContentStatusesAsync(context.Admission, [row], status!,
                    deferredCompletionCts.Token, AuthorizeSummaryAsync);
                if (accepted.Count == 0) {
                    throw new ProjectStructureEditConflictException();
                }
                outcome = outcome with { Kind = ProjectStructureAuthoringResultKind.Committed, Nodes = accepted,
                    Message = "The original summary status was saved." };
                RecordCurrentAuthoringOutcome(opening, outcome);
                if (IsCurrentAuthoring(opening, summaryOpening)) {
                    await AuthorizeActionAsync(context, access, write: false, deferredCompletionCts.Token);
                    await ApplySurfaceNodeUpdatesAsync(accepted);
                }
            } else {
                if (action == ProjectStructureAuthoringOperation.ExportWorkbook && !snapshot.CanExportWorkbook ||
                    action == ProjectStructureAuthoringOperation.ExportGantt && !snapshot.CanExportGantt) {
                    throw new UnauthorizedAccessException();
                }
                ProjectObjectMediaPayload media;
                string subtype;
                string title;
                string metadata;
                if (action == ProjectStructureAuthoringOperation.ExportWorkbook) {
                    media = new($"{SanitizeExportName(snapshot.RootTitle)}-progress-summary.xlsx",
                        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                        Convert.ToBase64String(ProjectStructureSummaryExporter.BuildWorkbook(snapshot.Summary)));
                    subtype = "excel";
                    title = $"{snapshot.RootTitle} progress workbook";
                    metadata = "{}";
                } else if (action == ProjectStructureAuthoringOperation.ExportGantt) {
                    media = await AssetCreationService.CreateTextAsync(ProjectFileSubtype.Mermaid,
                        $"{SanitizeExportName(snapshot.RootTitle)}-progress-summary.mmd",
                        ProjectStructureSummaryExporter.BuildMermaidGantt(snapshot.Summary, anchor), deferredCompletionCts.Token);
                    subtype = "mermaid";
                    title = $"{snapshot.RootTitle} gantt";
                    metadata = ProjectObjectMetadataSerializer.Serialize(new() {
                        File = new() { FileSubtype = ProjectFileSubtype.Mermaid, MermaidDiagramKind = MermaidDiagramKind.Gantt }
                    });
                } else {
                    throw new ArgumentException("Unknown summary export.");
                }
                var request = new ProjectObjectCreateRequest(ProjectObjectType.File, title, "Progress summary export",
                    "Generated from the structure progress summary modal.", snapshot.RootNodeId, ObjectSubtype: subtype, Media: media,
                    MetadataJson: metadata) {
                    ExpectedProjectAdmission = context.Admission, ExpectedParticipants = [opening.Node]
                };
                if (member is not null) {
                    request = await member.Uploads.PrepareAsync(context.Admission, request, deferredCompletionCts.Token);
                }
                await AuthorizeSummaryAsync(deferredCompletionCts.Token);
                invoked = true;
                var created = await ProjectWorkbenchService.CreateObjectAsync(context.Surface.ProjectId, request,
                    deferredCompletionCts.Token, AuthorizeSummaryAsync);
                outcome = outcome with { Kind = ProjectStructureAuthoringResultKind.Committed, Node = created,
                    Message = $"{created.Title} was saved ({created.Id})." };
                RecordCurrentAuthoringOutcome(opening, outcome);
                if (IsCurrentAuthoring(opening, summaryOpening)) {
                    await AuthorizeActionAsync(context, access, write: false, deferredCompletionCts.Token);
                    await RefreshCreatedActionAsync(context, created);
                }
            }
        } catch (Exception failure) {
            outcome = ContentFailure(opening, outcome, invoked, failure);
            RecordCurrentAuthoringOutcome(opening, outcome);
        } finally {
            opening.IsBusy = false;
            if (ReferenceEquals(opening, summaryOpening) && summaryDialog is not null) {
                summaryDialog = summaryDialog with { IsBusy = false, RequiresObservation = opening.RequiresObservation, Message = outcome.Message };
            }
            await RenderAuthoringOutcomeAsync();
        }
    }

    private ProjectStructureAuthoringOpening? BeginContentAction(ProjectStructureActionContext context, ProjectStructureNode node,
        ProjectStructureAuthoringOperation action) {
        if (!IsCurrentAction(context)) {
            return null;
        }
        var key = (context.Admission, node.Id, action);
        if (contentActions.TryGetValue(key, out var existing) && (existing.IsBusy || existing.RequiresObservation)) {
            return null;
        }
        var opening = new ProjectStructureAuthoringOpening(context, node) { IsBusy = true };
        contentActions[key] = opening;
        return opening;
    }

    private async Task ExportMindmapImageAsync(ProjectStructureNode? sourceNode = null, ProjectStructureActionContext? capturedContext = null) {
        var target = sourceNode ?? selectedNode;
        var canvas = workbenchRef;
        if (target is null || canvas is null) {
            return;
        }
        var context = capturedContext ?? CaptureActionContext();
        var opening = BeginContentAction(context, target, ProjectStructureAuthoringOperation.ExportCanvasImage);
        if (opening is null) {
            return;
        }
        var outcome = NewContentOutcome(opening, ProjectStructureAuthoringOperation.ExportCanvasImage);
        var invoked = false;
        await using var access = ObserveActionAccess();
        try {
            await access.StartAsync(_ => Task.CompletedTask, () => Task.CompletedTask);
            await AuthorizeActionAsync(context, access, write: true, deferredCompletionCts.Token);
            var base64 = await canvas.CaptureImageAsync();
            if (string.IsNullOrWhiteSpace(base64)) {
                throw new ProjectStructureEditConflictException();
            }
            await AuthorizeActionAsync(context, access, write: true, deferredCompletionCts.Token);
            invoked = true;
            var created = await ProjectWorkbenchService.CreateObjectAsync(context.Surface.ProjectId,
                new(ProjectObjectType.ImageAsset, $"{target.Title} mindmap image", "Canvas export",
                    "Generated from the current structure canvas viewport.", target.Id, ObjectSubtype: "png",
                    Media: new($"{SanitizeExportName(target.Title)}-mindmap.png", "image/png", base64)) {
                    ExpectedProjectAdmission = context.Admission, ExpectedParticipants = [target]
                }, deferredCompletionCts.Token, token => AuthorizeActionAsync(context, access, write: true, token));
            outcome = outcome with { Kind = ProjectStructureAuthoringResultKind.Committed, Node = created,
                Message = $"{created.Title} was saved ({created.Id})." };
            RecordCurrentAuthoringOutcome(opening, outcome);
            await AuthorizeActionAsync(context, access, write: false, deferredCompletionCts.Token);
            await RefreshCreatedActionAsync(context, created);
        } catch (Exception failure) {
            RecordCurrentAuthoringOutcome(opening, ContentFailure(opening, outcome, invoked, failure));
        } finally {
            EndContentAction(opening, ProjectStructureAuthoringOperation.ExportCanvasImage);
            await RenderAuthoringOutcomeAsync();
        }
    }

    private async Task CreateTranscriptFromRecordingAsync(ProjectStructureNode? recordingNode = null, ProjectStructureActionContext? capturedContext = null) {
        var target = recordingNode ?? selectedNode;
        if (target?.ObjectType != ProjectObjectType.Recording) {
            return;
        }
        var context = capturedContext ?? CaptureActionContext();
        var opening = BeginContentAction(context, target, ProjectStructureAuthoringOperation.CreateTranscript);
        if (opening is null) {
            return;
        }
        var outcome = NewContentOutcome(opening, ProjectStructureAuthoringOperation.CreateTranscript);
        await using var access = ObserveActionAccess();
        try {
            await access.StartAsync(_ => Task.CompletedTask, () => Task.CompletedTask);
            await AuthorizeActionAsync(context, access, write: true, deferredCompletionCts.Token);
            var created = await ProjectWorkbenchService.CreateObjectAsync(context.Surface.ProjectId,
                new(ProjectObjectType.Transcript, $"{target.Title} transcript", "Generated from recording",
                    $"Transcript scaffold created from recording '{target.Title}'.", target.Id, target.X + 280, target.Y + 120,
                    MetadataJson: ProjectObjectMetadataSerializer.Serialize(new() { Transcript = new() { TranscriptText = string.Empty } }),
                    NodeReferences: new() { TranscriptRecordingNodeId = TryParseCustomNodeArtifactId(target.Id) }) {
                    ExpectedProjectAdmission = context.Admission, ExpectedParticipants = [target]
                }, deferredCompletionCts.Token, token => AuthorizeActionAsync(context, access, write: true, token));
            outcome = outcome with { Kind = ProjectStructureAuthoringResultKind.PartialCommit, Node = created,
                Message = $"Transcript scaffold {created.Id} was saved; its recording link is pending." };
            RecordCurrentAuthoringOutcome(opening, outcome);
            await AuthorizeActionAsync(context, access, write: true, deferredCompletionCts.Token);
            var link = await ProjectWorkbenchService.LinkObjectsDetailedAsync(context.Admission, target.Id, created.Id,
                ProjectObjectLinkKind.DerivedFrom, [target, created], deferredCompletionCts.Token,
                token => AuthorizeActionAsync(context, access, write: true, token));
            outcome = outcome with { Kind = ProjectStructureAuthoringResultKind.Committed, Link = link,
                Message = $"Transcript scaffold {created.Id} was saved and linked to its recording. No audio recognition was requested." };
            RecordCurrentAuthoringOutcome(opening, outcome);
            await AuthorizeActionAsync(context, access, write: false, deferredCompletionCts.Token);
            await RefreshCreatedActionAsync(context, created);
        } catch (Exception failure) {
            RecordCurrentAuthoringOutcome(opening, ContentFailure(opening, outcome, true, failure));
        } finally {
            EndContentAction(opening, ProjectStructureAuthoringOperation.CreateTranscript);
            await RenderAuthoringOutcomeAsync();
        }
    }

    private async Task OpenTranscriptActionAsync(ProjectLlmActionKind actionKind, string? nodeId = null, ProjectStructureActionContext? capturedContext = null) {
        var context = capturedContext ?? CaptureActionContext();
        var node = context.Surface.Nodes.FirstOrDefault(node => node.Id == (nodeId ?? selectedNode?.Id));
        if (!IsCurrentAction(context) || node?.ObjectType != ProjectObjectType.Transcript || !Enum.IsDefined(actionKind)) {
            return;
        }
        var opening = new ProjectStructureAuthoringOpening(context, node);
        transcriptOpening = opening;
        var metadata = ProjectObjectMetadataSerializer.Parse(node.MetadataJson);
        pendingTranscriptAction = new(node.Id, node.Title, actionKind, null,
            metadata.Transcript?.LastProviderName ?? string.Empty, [], string.Empty) {
            OpeningId = opening.Id, Phase = ContentConfirmationPhase.Loading
        };
        await using var access = ObserveActionAccess();
        try {
            await access.StartAsync(_ => Task.CompletedTask, () => Task.CompletedTask);
            await AuthorizeActionAsync(context, access, write: false, deferredCompletionCts.Token);
            var providers = (await ProviderRuntimeProfileSource.ListProvidersAsync(deferredCompletionCts.Token))
                .Where(provider => provider.IsEnabled && provider.Purpose == ProviderProfilePurpose.Chat).ToArray();
            await AuthorizeActionAsync(context, access, write: false, deferredCompletionCts.Token);
            if (IsCurrentAuthoring(opening, transcriptOpening)) {
                pendingTranscriptAction = pendingTranscriptAction! with { Providers = providers,
                    SelectedProviderId = providers.FirstOrDefault(provider => provider.Id == node.NodeReferences?.TranscriptProviderProfileId)?.Id ?? providers.FirstOrDefault()?.Id,
                    Phase = ContentConfirmationPhase.Ready };
            }
        } catch (Exception failure) {
            LogContentFailure(opening, ProjectStructureAuthoringOperation.TranscriptAnalysis, failure);
            if (IsCurrentAuthoring(opening, transcriptOpening)) {
                pendingTranscriptAction = pendingTranscriptAction! with { Phase = ContentConfirmationPhase.Ready,
                    Error = "Provider choices could not be loaded. Close and reopen this confirmation." };
            }
        }
        await RenderAuthoringOutcomeAsync();
    }

    private void CancelTranscriptAction() {
        pendingTranscriptAction = null;
        transcriptOpening = null;
    }

    private Task ExecuteTranscriptActionAsync() => ExecuteTranscriptActionAsync(transcriptOpening, pendingTranscriptAction);

    private async Task ExecuteTranscriptActionAsync(ProjectStructureAuthoringOpening? opening, ProjectStructureTranscriptActionDialogState? dialog) {
        if (opening is null || dialog is null || dialog.OpeningId != opening.Id || dialog.Phase != ContentConfirmationPhase.Ready ||
            !TryBeginAuthoring(opening, transcriptOpening)) {
            return;
        }
        var context = opening.Context;
        var node = opening.Node;
        var outcome = NewContentOutcome(opening, ProjectStructureAuthoringOperation.TranscriptAnalysis);
        var dispatched = 0;
        await using var access = ObserveActionAccess();
        try {
            await access.StartAsync(_ => Task.CompletedTask, () => Task.CompletedTask);
            await AuthorizeActionAsync(context, access, write: true, deferredCompletionCts.Token);
            var provider = dialog.Providers.FirstOrDefault(provider => provider.Id == dialog.SelectedProviderId)
                ?? throw new ArgumentException("Select an available provider before sending this transcript.");
            var metadata = ProjectObjectMetadataSerializer.Parse(node.MetadataJson);
            var transcriptText = string.IsNullOrWhiteSpace(metadata.Transcript?.TranscriptText) ? node.Notes : metadata.Transcript.TranscriptText;
            if (string.IsNullOrWhiteSpace(transcriptText)) {
                throw new ArgumentException("Transcript text is required before running an LLM action.");
            }
            await ProjectWorkbenchService.RequireContentCurrentAsync(context.Admission, node, deferredCompletionCts.Token);
            await AuthorizeActionAsync(context, access, write: true, deferredCompletionCts.Token);
            var prompt = BuildTranscriptPrompt(dialog.ActionKind, node.Title, transcriptText);
            var authorization = await TranscriptFirewall.AuthorizeAsync(PromptChannel.WorkbenchTranscript, () =>
                new(PromptChannel.WorkbenchTranscript, prompt, ProjectId: context.Admission.ProjectId) {
                    OperationId = outcome.SubmissionId, RevalidateAsync = VerifySourceAsync
                }, deferredCompletionCts.Token);
            if (!authorization.Inspection.Allowed) {
                throw new UnauthorizedAccessException(authorization.Inspection.Message);
            }

            async ValueTask VerifySourceAsync(CancellationToken token) {
                await AuthorizeActionAsync(context, access, write: true, token);
                await ProjectWorkbenchService.RequireContentCurrentAsync(context.Admission, node, token);
            }

            async ValueTask VerifyDispatchAsync(CancellationToken token) {
                await VerifySourceAsync(token);
                await authorization.RequireCurrentAsync(token);
                token.ThrowIfCancellationRequested();
                Interlocked.Exchange(ref dispatched, 1);
            }

            pendingTranscriptAction = dialog with { Phase = ContentConfirmationPhase.Submitting, Error = string.Empty };
            outcome = outcome with { ProviderId = provider.Id };
            var result = await ProviderPromptExecutionService.ExecuteAsync(new(provider.Id, prompt, ModelOverride: provider.DefaultModel,
                OutputFormat: "Markdown") { RevalidateAsync = VerifyDispatchAsync }, deferredCompletionCts.Token);
            if (result.IsFailure || result.Value is null) {
                throw new InvalidOperationException("The provider did not return an accepted result. Observe the original request before sending it again.");
            }
            opening.RequiresObservation = true;
            outcome = outcome with { ExternalEffect = ProjectStructureExternalEffectState.Completed, TranscriptResponse = result.Value };
            await authorization.RequireCurrentAsync(deferredCompletionCts.Token);
            await AuthorizeActionAsync(context, access, write: true, deferredCompletionCts.Token);
            metadata.Transcript ??= new();
            metadata.Transcript.TranscriptText = transcriptText;
            metadata.Transcript.LastActionKind = dialog.ActionKind;
            metadata.Transcript.LastProviderName = result.Value.ProviderName;
            metadata.Transcript.LastGeneratedAtUtc = DateTimeOffset.UtcNow;
            var references = node.NodeReferences?.Clone() ?? new();
            references.TranscriptProviderProfileId = provider.Id;
            var output = result.Value.OutputText.Trim();
            switch (dialog.ActionKind) {
                case ProjectLlmActionKind.Summarize:
                    metadata.Transcript.SummaryText = output;
                    break;
                case ProjectLlmActionKind.FindMyTasks:
                    metadata.Transcript.MyTasksText = output;
                    break;
                case ProjectLlmActionKind.FindOthersDeliveries:
                    metadata.Transcript.OthersDeliveriesText = output;
                    break;
                default:
                    throw new ArgumentException("Unknown transcript action.");
            }
            var updated = await ProjectWorkbenchService.UpdateContentMetadataAsync(context.Admission, node,
                ProjectObjectMetadataSerializer.SerializePreservingUnknownProperties(node.MetadataJson, metadata), "Review", references, deferredCompletionCts.Token,
                token => AuthorizeActionAsync(context, access, write: true, token))
                ?? throw new ProjectStructureEditConflictException();
            outcome = outcome with { Kind = ProjectStructureAuthoringResultKind.Committed, Node = updated,
                Message = $"{ResolveTranscriptActionLabel(dialog.ActionKind)} was saved for the original transcript." };
            RecordCurrentAuthoringOutcome(opening, outcome);
            if (IsCurrentAuthoring(opening, transcriptOpening)) {
                await AuthorizeActionAsync(context, access, write: false, deferredCompletionCts.Token);
                pendingTranscriptAction = dialog with { Phase = ContentConfirmationPhase.Completed, Error = outcome.Message };
                await ApplySurfaceNodeUpdatesAsync([updated]);
            }
        } catch (Exception failure) {
            if (Volatile.Read(ref dispatched) != 0 && outcome.ExternalEffect == ProjectStructureExternalEffectState.NotStarted) {
                outcome = outcome with { ExternalEffect = ProjectStructureExternalEffectState.Dispatched };
            }
            outcome = ContentFailure(opening, outcome, outcome.ExternalEffect != ProjectStructureExternalEffectState.NotStarted, failure);
            RecordCurrentAuthoringOutcome(opening, outcome);
            if (IsCurrentAuthoring(opening, transcriptOpening)) {
                pendingTranscriptAction = dialog with { Error = outcome.Message,
                    Phase = opening.RequiresObservation ? ContentConfirmationPhase.ObservationRequired : ContentConfirmationPhase.Ready };
            }
        } finally {
            opening.IsBusy = false;
            await RenderAuthoringOutcomeAsync();
        }
    }

    private void HandleTranscriptProviderChanged(ChangeEventArgs args) {
        if (pendingTranscriptAction is not { Phase: ContentConfirmationPhase.Ready } dialog || transcriptOpening is not { IsBusy: false, RequiresObservation: false }) {
            return;
        }
        pendingTranscriptAction = dialog with { SelectedProviderId = Guid.TryParse(args.Value?.ToString(), out var id) ? id : null, Error = string.Empty };
    }

    private static ProjectStructureAuthoringOutcome NewContentOutcome(ProjectStructureAuthoringOpening opening, ProjectStructureAuthoringOperation operation)
        => new(opening.Id, Guid.NewGuid(), opening.Context.Admission, operation, ProjectStructureAuthoringResultKind.Rejected,
            "The original content action was not accepted.") { SourceNodeId = opening.Node.Id };

    private ProjectStructureAuthoringOutcome ContentFailure(ProjectStructureAuthoringOpening opening,
        ProjectStructureAuthoringOutcome outcome, bool invoked, Exception failure) {
        LogContentFailure(opening, outcome.Operation, failure);
        var saved = outcome.Node is not null || outcome.Nodes.Count > 0;
        opening.RequiresObservation |= saved && outcome.Kind == ProjectStructureAuthoringResultKind.PartialCommit ||
            outcome.ExternalEffect != ProjectStructureExternalEffectState.NotStarted || invoked && !IsKnownGraphRejection(failure);
        return outcome with {
            Failure = failure,
            Kind = saved ? outcome.Kind : outcome.ExternalEffect == ProjectStructureExternalEffectState.Completed
                ? ProjectStructureAuthoringResultKind.PartialCommit : opening.RequiresObservation
                    ? ProjectStructureAuthoringResultKind.Unconfirmed : ProjectStructureAuthoringResultKind.Rejected,
            Message = saved ? $"{outcome.Message} The follow-up did not finish. Observe the saved result before repeating this action. Original lifetime: {opening.Context.Admission.LifetimeId:D}."
                : outcome.ExternalEffect == ProjectStructureExternalEffectState.Completed
                    ? $"The provider request completed. Saving its result to the original target was refused or could not be confirmed. Do not resend this request. Original lifetime: {opening.Context.Admission.LifetimeId:D}."
                    : opening.RequiresObservation ? "The original action is unconfirmed. Observe its outcome before repeating it."
                        : $"The original target, content revision or input is no longer valid. Reopen the action from the current native state. Original lifetime: {opening.Context.Admission.LifetimeId:D}."
        };
    }

    private void LogContentFailure(ProjectStructureAuthoringOpening opening, ProjectStructureAuthoringOperation action, Exception failure)
        => Logger.LogWarning("Content action {Action} for project {ProjectId}, lifetime {LifetimeId}, opening {OpeningId} stopped with {FailureType}.",
            action, opening.Context.Admission.ProjectId, opening.Context.Admission.LifetimeId, opening.Id, failure.GetType().Name);

    private void EndContentAction(ProjectStructureAuthoringOpening opening, ProjectStructureAuthoringOperation action) {
        opening.IsBusy = false;
        if (!opening.RequiresObservation) {
            contentActions.Remove((opening.Context.Admission, opening.Node.Id, action));
        }
    }

    private bool HasOriginalContentAuthority(ProjectStructureActionContext context)
        => !deferredCompletionCts.IsCancellationRequested && ReferenceEquals(context.Actor, InsightsAuthentication) &&
            ContentDatabase.Profile.Profile.Id == context.Admission.DatabaseProfileId && ContentDatabase.Generation == context.RuntimeGeneration;
}
