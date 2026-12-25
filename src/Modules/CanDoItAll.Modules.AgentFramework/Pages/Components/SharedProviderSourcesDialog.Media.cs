using CanDoItAll.AgentFramework.SharedProviders.UI;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;

namespace CanDoItAll.Modules.AgentFramework.Pages.Components;

public partial class SharedProviderSourcesDialog {
    private sealed record MediaDialog(SharedProviderSourceOrigin Origin, string Name, SharedMediaPreview Preview, SharedMediaOffer[] Offers);
    private MediaDialog? mediaDialog;

    private async Task DiscoverMediaAsync(SharedProviderSourceOrigin origin, string name) {
        var operation = ++generation;
        var sequence = sourceChangeSequence;
        operationBusy = true;
        loadError = string.Empty;
        try {
            var result = await opening!.WriteAsync(() => ManagementService.PreviewMediaAsync(origin.SourceId, ownerToken),
                () => IsCurrent(operation) && Resolve(origin) is not null, ownerToken);
            if (!IsCurrent(operation) || Resolve(origin) is null || result.SourceRevision != origin.ConcurrencyToken ||
                sequence != sourceChangeSequence) {
                return;
            }
            var offers = result.Catalog.Publications.Select(publication => {
                var local = result.Local.SingleOrDefault(item => item.PublicationId == publication.PublicationId);
                var approved = local?.Enabled.Length > 0;
                var changed = approved && local!.ApprovedRevision != publication.Revision;
                var choices = publication.Services.Select(service => {
                    var details = string.Join(", ", service.Models.Select(id => publication.ModelNames[id]));
                    if (service.Voices.Length > 0) {
                        details += $" · Voices {string.Join(", ", service.Voices)}";
                    }
                    var saved = local?.Enabled.SingleOrDefault(item => item.Operation == service.Operation);
                    var exact = saved is not null && saved.DefaultModel == service.DefaultModel &&
                        saved.Models.SequenceEqual(service.Models) && saved.Voices.SequenceEqual(service.Voices);
                    changed |= saved is not null && !exact;
                    return new SharedMediaChoice(SharedProviderPresentationMapper.MediaName(service.Operation), details, service.DefaultModel) {
                        Selected = exact
                    };
                }).ToArray();
                return new SharedMediaOffer(publication.PublicationId, publication.Name, publication.IsPrivate, approved, changed, choices);
            }).ToArray();
            mediaDialog = new(origin, name, result, offers);
        } catch (UnauthorizedAccessException) {
            RetireAccess();
        } catch (OperationCanceledException) when (ownerToken.IsCancellationRequested) {
        } catch (Exception) {
            if (IsCurrent(operation)) {
                loadError = "Could not read shared services. Check the connection, the publisher's version and its catalog access.";
            }
        } finally {
            if (IsCurrent(operation)) {
                operationBusy = false;
                StateHasChanged();
            }
        }
    }

    private void CloseMedia(MediaDialog dialog) {
        if (!operationBusy && ReferenceEquals(dialog, mediaDialog)) {
            mediaDialog = null;
        }
    }

    private Task ApproveMediaAsync(MediaDialog dialog, SharedMediaOffer choice) {
        if (!ReferenceEquals(mediaDialog, dialog) || isBusy || isLoading || Resolve(dialog.Origin) is not { } source ||
            !dialog.Offers.Any(item => ReferenceEquals(item, choice))) {
            return Task.CompletedTask;
        }
        var remote = dialog.Preview.Catalog.Publications.Single(item => item.PublicationId == choice.PublicationId);
        var local = dialog.Preview.Local.SingleOrDefault(item => item.PublicationId == choice.PublicationId);
        var selected = remote.Services.Where((_, index) => choice.Services[index].Selected).ToArray();
        if (selected.Length > 0 && choice.SelectedDefault is null || selected.Length == 0 && !choice.HasApproval) {
            return Task.CompletedTask;
        }
        var approval = new SharedMediaApproval(dialog.Origin.ConcurrencyToken, local?.ImportRevision,
            choice.PublicationId, remote.Revision, choice.SelectedDefault ?? string.Empty, selected);
        mediaDialog = null;
        var attempt = new SharedProviderSourceMutationAttempt(source.Source.Id, SharedProviderSourceMutationKind.ApproveMedia, source);
        return RunSourceMutationAsync(async token =>
            (await ManagementService.ApproveMediaAsync(source.Source.Id, approval, token)).Change, "Shared services updated", attempt);
    }
}
