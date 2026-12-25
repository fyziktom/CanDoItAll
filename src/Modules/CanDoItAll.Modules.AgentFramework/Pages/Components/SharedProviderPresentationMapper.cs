using CanDoItAll.AgentFramework.SharedProviders.UI;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.SharedProviders.Abstractions;

namespace CanDoItAll.Modules.AgentFramework.Pages.Components;

internal static class SharedProviderPresentationMapper {
    public static SharedProviderSourceValues SourceValues(SharedProviderSourceSnapshot source) => new(source.Name,
        source.BaseUri.AbsoluteUri, source.ApiTokenSecretId, source.IsEnabled,
        source.NetworkPolicy == SharedProviderSourceNetworkPolicy.AllowPrivateNetwork);

    public static SharedProviderSourcePresentation Source(SharedProviderSourceOrigin origin, SharedProviderSourceManagementSnapshot item) =>
        new(origin, item.Source.Name, item.Source.BaseUri, item.Source.ApiTokenSecretId, item.Source.IsEnabled,
            item.Source.NetworkPolicy == SharedProviderSourceNetworkPolicy.AllowPrivateNetwork, item.Source.Status switch {
                SharedProviderSourceStatus.NeverSynchronized => SharedProviderSourceAvailability.NeverSynchronized,
                SharedProviderSourceStatus.Available => SharedProviderSourceAvailability.Available,
                SharedProviderSourceStatus.SourceOffline => SharedProviderSourceAvailability.SourceOffline,
                SharedProviderSourceStatus.AuthorizationFailed => SharedProviderSourceAvailability.AuthorizationFailed,
                SharedProviderSourceStatus.SourceIdentityMismatch => SharedProviderSourceAvailability.SourceIdentityMismatch,
                SharedProviderSourceStatus.IncompatibleContract => SharedProviderSourceAvailability.IncompatibleContract,
                _ => throw new ArgumentOutOfRangeException(nameof(item))
            }, item.Source.LastStatusMessage, item.Imports.Count);

    public static SharedProviderImportBaseline Baseline(SharedProviderImportedProfileSnapshot import) =>
        new(import.ImportId, import.ProviderProfileId, import.SourceId, import.RemotePublicationId,
            import.ImportConcurrencyToken, import.ProviderConcurrencyToken, new(import.LocalAlias, import.IsEnabled, import.Trust));

    public static SharedProviderProfilePresentation? Sharing(SharedProviderProfileSharingSnapshot? state) => state is null ? null :
        new(state.Ownership switch {
            SharedProviderProfileOwnership.Local => SharedProviderOwnership.Local,
            SharedProviderProfileOwnership.Imported => SharedProviderOwnership.Imported,
            SharedProviderProfileOwnership.RuntimeOnly => SharedProviderOwnership.RuntimeOnly,
            _ => throw new ArgumentOutOfRangeException(nameof(state))
        }, state.Publication is { } publication ? new(publication.PublicId, publication.IsPublished) {
            HasMediaGrants = publication.HasMediaGrants
        } : null,
            state.Eligibility is { } eligibility ? new(eligibility.IsEligible, eligibility.SanitizedReason,
                eligibility.Models.Select(model => new SharedProviderEligibleModelPresentation(model.UpstreamModelId, model.Capabilities)).ToArray()) : null,
            state.Import is { } import ? new(Baseline(import), import.SourceName, import.RemoteDisplayName, import.Purpose,
                import.Transport, import.DefaultModelId, import.SelectionState == SharedProviderSelectionState.Selected,
                Availability(import.AvailabilityState), import.Models) {
                    PublisherIsPrivate = import.PublisherIsPrivate,
                    MediaOnly = import.MediaOnly,
                    MediaServices = import.MediaServices.Select(MediaName).ToArray(),
                    TrustNeedsReview = import.TrustNeedsReview
                } : null);

    public static string MediaName(SharedMediaOperation operation) => operation switch {
        SharedMediaOperation.TranscribeSpeech => "Speech to text",
        SharedMediaOperation.SynthesizeSpeech => "Text to speech",
        SharedMediaOperation.TranscribeRealtimeSpeech => "Realtime speech to text",
        SharedMediaOperation.SynthesizeRealtimeSpeech => "Realtime text to speech",
        SharedMediaOperation.Decide => "Structured decisions",
        SharedMediaOperation.GenerateImage => "Image generation",
        SharedMediaOperation.EditImage => "Image editing",
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    private static SharedProviderImportAvailability Availability(SharedProviderAvailabilityState availability) => availability switch {
        SharedProviderAvailabilityState.Available => SharedProviderImportAvailability.Available,
        SharedProviderAvailabilityState.Unpublished => SharedProviderImportAvailability.Unpublished,
        SharedProviderAvailabilityState.Missing => SharedProviderImportAvailability.Missing,
        SharedProviderAvailabilityState.SourceOffline => SharedProviderImportAvailability.SourceOffline,
        SharedProviderAvailabilityState.AuthorizationFailed => SharedProviderImportAvailability.AuthorizationFailed,
        SharedProviderAvailabilityState.SourceIdentityMismatch => SharedProviderImportAvailability.SourceIdentityMismatch,
        SharedProviderAvailabilityState.IncompatibleContract => SharedProviderImportAvailability.IncompatibleContract,
        _ => throw new ArgumentOutOfRangeException(nameof(availability))
    };
}
