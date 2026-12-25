using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers.UI;
using CanDoItAll.Editing;

namespace CanDoItAll.Modules.AgentFramework.Pages.Components;

public partial class AgentProviderProfilesPanel {
    private Impact? impact;
    private bool readingImpact;

    private sealed record Impact(ProviderEditorIntent Intent, ProviderEditorSubmission Submission,
        EditingUiGrant Grant, ModelUse[] Affected, bool Incomplete);

    private static bool NeedsReview(ProviderProfileEditorModel original, ProviderProfileEditorModel draft) {
        if (original.IsEnabled && !draft.IsEnabled || original.IsPrivateProvider != draft.IsPrivateProvider ||
            original.BaseUrl != draft.BaseUrl || original.Kind != draft.Kind ||
            original.ApiKeyEnvironmentVariable != draft.ApiKeyEnvironmentVariable) {
            return true;
        }
        var previous = InferenceServices.Read(original.ConfigurationJson);
        var proposed = InferenceServices.Read(draft.ConfigurationJson);
        if (previous is null) {
            return proposed is not null;
        }
        return previous.Services.Any(old => proposed?.Services.SingleOrDefault(s => s.Operation == old.Operation) is not { } next ||
            old.DefaultModel != next.DefaultModel || old.Models.Except(next.Models, StringComparer.Ordinal).Any() ||
            !(old.Voices ?? []).SequenceEqual(next.Voices ?? [], StringComparer.Ordinal));
    }

    private async Task<bool> ReviewBeforeSaveAsync(ProviderEditorIntent intent) {
        if (opening is null || session.Original is not { } original || intent.Target.ProviderId is not { } id) {
            return false;
        }
        var token = session.TargetCancellationToken;
        EditingUiGrant? grant = null;
        try {
            if (!NeedsReview(original, session.Draft)) {
                return false;
            }
            readingImpact = true;
            var submission = ProviderEditorSubmission.Capture(session.Draft, session.Editor);
            await RenderCurrentAsync();
            var snapshot = await ModelNotices.ReadImpactAsync(opening, id, token);
            grant = snapshot.Grant;
            if (!IsCurrent(intent.Target) || grant.Lifetime.IsCancellationRequested || submission.HasLaterEdits(session.Draft)) {
                return true;
            }
            var affected = snapshot.Report.Uses.Where(use => use.ProviderId == id && use.Key.Kind != ModelUseKind.Profile).ToArray();
            if (affected.Length == 0 && snapshot.Report.Limitations.Count == 0) {
                return false;
            }
            CloseImpact();
            impact = new(intent, submission, grant, affected, snapshot.Report.Limitations.Count != 0);
            grant = null;
            return true;
        } catch (JsonException) {
            NotificationService.Warning("Provider change not saved", "Review the service configuration and retry.");
            return true;
        } catch (OperationCanceledException) when (token.IsCancellationRequested || grant?.Lifetime.IsCancellationRequested == true) {
            return true;
        } catch (Exception) {
            if (IsCurrent(intent.Target)) {
                NotificationService.Warning("Provider change not saved", "Could not verify dependencies. Check your access and retry the review.");
            }
            return true;
        } finally {
            grant?.Dispose();
            readingImpact = false;
        }
    }

    private void CloseImpact() {
        impact?.Grant.Dispose();
        impact = null;
    }

    private async Task ConfirmImpactAsync(Impact current) {
        if (impact != current || current.Grant.Lifetime.IsCancellationRequested || !IsCurrent(current.Intent.Target) ||
            current.Submission.HasLaterEdits(session.Draft)) {
            CloseImpact();
            NotificationService.Warning("Review expired", "Check the current provider settings before saving again.");
            return;
        }
        CloseImpact();
        await ExecuteCoreAsync(current.Intent, current.Submission);
    }
}
