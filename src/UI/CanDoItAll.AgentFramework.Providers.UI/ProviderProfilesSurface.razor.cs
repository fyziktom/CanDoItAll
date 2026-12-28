using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace CanDoItAll.AgentFramework.Providers.UI;

public partial class ProviderProfilesSurface : IDisposable {
    [Parameter, EditorRequired] public IProviderProfilesView View { get; set; } = default!;
    [Parameter] public RenderFragment<ProviderHostSlotContext>? SharingSlot { get; set; }
    [Parameter] public RenderFragment? ModelReviewSlot { get; set; }
    [Parameter] public ProviderLifecycleSnapshot? Lifecycle { get; set; }
    [Parameter] public RenderFragment<ProviderHostSlotContext>? HistorySlot { get; set; }
    [Parameter] public RenderFragment<ProviderHostSlotContext>? ConnectionsSlot { get; set; }
    [Parameter] public RenderFragment<ProviderHostSlotContext>? SourceRefreshSlot { get; set; }

    private readonly HashSet<string> collapsedCategories = [];
    private string providerSearch = string.Empty;
    private string pendingFilter = string.Empty;
    private IReadOnlyList<string> tagFilters = [];
    private ProviderCatalogCategory? selectedCategory;
    private bool? enabledFilter;
    private bool disposed;
    private IReadOnlyList<ProviderProfile> providers => View.Providers;
    private IReadOnlyList<ProviderSecretChoice> secrets => View.Secrets;
    private ProviderProfileEditorModel providerModel => View.Editor.Model;
    private sealed record DefaultChange(ProviderEditorTarget Target, string? Revision, string Endpoint,
        ProviderKind Kind, ProviderProfilePurpose Purpose, ProviderTransportKind Transport, bool Private,
        string Current, string Proposed, long CredentialRevision);
    private DefaultChange? proposedChange;
    private bool PublicOpenAi => !View.SourceManaged && providerModel.Kind == ProviderKind.OpenAi &&
        SelectedProvider is not { ConnectorPluginKey: not ("" or ProviderProfile.OpenAiConnectorKey) } &&
        ProviderLifecycleRules.IsPublicEndpoint(providerModel.BaseUrl);

    private ModelRetirement? Retirement(string model) {
        if (!PublicOpenAi) {
            return null;
        }
        var operation = providerModel.Purpose == ProviderProfilePurpose.ImageGeneration
            ? AgentProviderOperationKind.GenerateImage : AgentProviderOperationKind.CompleteChat;
        return Lifecycle is null ? ProviderLifecycleRules.FindPublic(operation, model) : Lifecycle.FindPublic(operation, model);
    }

    private DefaultChange? CompareDefault(ProviderEditorTarget target, string? candidate) {
        if (!Current(target) || View.SourceManaged || string.IsNullOrWhiteSpace(candidate) ||
            candidate == providerModel.DefaultModel || !providerModel.SuggestedModels.Contains(candidate, StringComparer.Ordinal)) {
            return null;
        }
        return new(target, Lifecycle?.Revision, providerModel.BaseUrl, providerModel.Kind, providerModel.Purpose,
            providerModel.Transport, providerModel.IsPrivateProvider, providerModel.DefaultModel, candidate,
            View.Editor.Revision(new(providerModel, nameof(providerModel.ApiKeyEnvironmentVariable))));
    }

    private void ApplyDefault(DefaultChange change) {
        if (isBusy || View.WritesBlocked || proposedChange != change || CompareDefault(change.Target, change.Proposed) != change ||
            Retirement(change.Proposed) is not null || PublicOpenAi && Lifecycle?.ConfigurationError is not null) {
            return;
        }
        proposedChange = null;
        SetField(change.Target, View.Editor, nameof(providerModel.DefaultModel), change.Proposed, value => providerModel.DefaultModel = value);
    }
    private EditContext providerEditContext => View.Editor.Context;
    private IReadOnlyList<string> providerTagValues => providerModel.Tags;
    private bool isLoading => View.CatalogLoadState == ProviderProfilesLoadState.Loading;
    private bool isBusy => View.IsBusy;
    private bool SelectedProviderIsSourceManaged => View.SourceManaged;
    private ProviderProfile? SelectedProvider => View.SelectedProvider;
    private bool sharedConnectionsOpen {
        get => View.State.SharedConnectionsOpen;
        set => View.SetSharedConnectionsOpen(value);
    }
    private int providerEditorTabIndex => ProviderEditorSections.IndexOf(View.State.Section);
    private string suggestedModelsText => View.SourceManaged && SelectedProvider is { } provider
            ? string.Join(Environment.NewLine, providerModel.SuggestedModels.Select(provider.GetModelDisplayName))
            : View.Editor.SuggestedModelsText;
    private string ProviderDefaultModelText => View.SourceManaged && SelectedProvider is { } provider
            ? provider.GetModelDisplayName(providerModel.DefaultModel) : providerModel.DefaultModel;
    private bool HasUnlistedSecretReference => !string.IsNullOrWhiteSpace(providerModel.ApiKeyEnvironmentVariable) &&
        !secrets.Any(secret => string.Equals(secret.Reference, providerModel.ApiKeyEnvironmentVariable, StringComparison.OrdinalIgnoreCase));
    private IReadOnlyList<ProviderProfile>? catalogSnapshot;
    private ProviderCatalogItem[] catalogItems = [];

    private IReadOnlyList<ProviderCatalogItem> FilteredProviders {
        get {
            var current = providers;
            if (!ReferenceEquals(current, catalogSnapshot)) {
                catalogItems = current.DistinctBy(provider => provider.Id)
                    .Select(provider => new ProviderCatalogItem(provider, ProviderCatalogGrouping.Resolve(provider)))
                    .OrderBy(item => item.Category)
                    .ThenBy(item => item.Profile.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.Profile.Id)
                    .ToArray();
                catalogSnapshot = current;
            }
            return catalogItems.Where(item => MatchesFilters(item.Profile)).ToArray();
        }
    }

    private bool MatchesFilters(ProviderProfile provider) =>
        (!enabledFilter.HasValue || provider.IsEnabled == enabledFilter.Value) &&
        tagFilters.All(tag => provider.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) && MatchesProviderSearch(provider);

    private IReadOnlyList<string> AvailableProviderTags => providers.SelectMany(provider => provider.Tags)
        .Where(tag => !string.IsNullOrWhiteSpace(tag)).Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(StringComparer.OrdinalIgnoreCase).ToArray();


    private Task LoadAsync() => View.RefreshAsync();
    private bool Current(ProviderEditorTarget target) => !disposed && target.Activation == View.Activation && ReferenceEquals(target.Context, View.Editor.Context);
    private Task ResetProviderAsync(ProviderEditorTarget target) => Current(target) ? View.NewAsync() : Task.CompletedTask;
    private void ManageServices(ProviderEditorTarget target) {
        if (Current(target)) {
            View.Editor.RuntimeTabIndex = 0;
            View.SelectSection(ProviderEditorSection.Runtime);
        }
    }
    // A tab click dispatched before New or another selection replaced the editor still arrives at the replaced tabs;
    // like every editor intent, it changes only the editor it was made in.
    private void SelectSection(ProviderEditorTarget target, int index) {
        if (Current(target)) {
            View.SelectSection(ProviderEditorSections.At(index).Section);
        }
    }
    private void SetField<T>(ProviderEditorTarget target, ProviderEditorDraft editor, string property, T value, Action<T> assign) {
        if (Current(target) && View.CanEdit && !View.SourceManaged) {
            assign(value);
            editor.Notify(property);
        }
    }
    private void ChangeVoiceHttp(ProviderEditorTarget target, Func<VoiceHttpConfiguration, VoiceHttpConfiguration> change) {
        if (Current(target) && View.CanEdit && !View.SourceManaged) {
            View.Editor.ChangeVoiceHttp(change);
        }
    }
    private void ChooseSpeechModel(ProviderEditorTarget target, string? model) {
        if (!Current(target) || model == View.Editor.VoiceHttp?.SpeechModel) {
            return;
        }
        var entry = View.Editor.SpeechModels.FirstOrDefault(item => item.Id == model);
        if (entry is null && !string.IsNullOrEmpty(model)) {
            return;
        }
        ChangeVoiceHttp(target, current => current with {
            SpeechModel = entry?.Id, Voices = entry?.Voices.ToArray() ?? []
        });
    }

    private void ChangeProviderKind(ProviderEditorTarget target, ProviderKind kind) {
        if (Current(target) && View.CanEdit && !View.SourceManaged) {
            View.Editor.ChangeKind(kind);
        }
    }
    private Task HandleProviderTreeSelectAsync(string nodeId) {
        if (ProviderProfileTreeNodeBuilder.ReadCategory(nodeId) is { } category) {
            collapsedCategories.Remove(nodeId);
            return BrowseAsync(category);
        }
        return ProviderProfileTreeNodeBuilder.TryReadProviderId(nodeId, out var id)
            ? OpenProviderAsync(id) : Task.CompletedTask;
    }
    private Task OpenProviderAsync(Guid id) =>
        !disposed && providers.Any(provider => provider.Id == id) ? View.SelectAsync(id) : Task.CompletedTask;

    private Task BrowseAsync(ProviderCatalogCategory? category) {
        selectedCategory = category;
        return View.CatalogOpen ? Task.CompletedTask : View.BrowseAsync();
    }

    private void HandleProviderTreeToggleAsync(string nodeId) {
        if (!collapsedCategories.Add(nodeId)) {
            collapsedCategories.Remove(nodeId);
        }
    }
    private void ChangeCategory(ProviderEditorTarget target, ProviderCatalogCategory value) {
        if (Current(target) && View.CanEdit && !View.SourceManaged &&
            ProviderCatalogGrouping.TryRead(providerModel.ConfigurationJson, out var current) && value != current) {
            providerModel.ConfigurationJson = ProviderCatalogGrouping.Write(providerModel.ConfigurationJson, value);
            View.Editor.Notify(nameof(providerModel.ConfigurationJson));
        }
    }
    private void ChangeProviderTags(ProviderEditorTarget target, IReadOnlyList<string> value) {
        if (Current(target) && View.CanEdit && !View.SourceManaged) {
            providerModel.Tags = value.ToList();
            View.Editor.Notify(nameof(providerModel.Tags));
        }
    }
    private void SetPendingTag(ProviderEditorTarget target, ProviderEditorDraft editor, string value) {
        if (Current(target) && View.CanEdit && !View.SourceManaged) {
            editor.PendingTag = value;
        }
    }
    private void ChangeSuggestedModels(ProviderEditorTarget target, string? value) {
        if (Current(target) && View.CanEdit && !View.SourceManaged) {
            View.Editor.SuggestedModelsText = value ?? string.Empty;
        }
    }
    public void Dispose() => disposed = true;
    private void ResetProviderSearch() {
        providerSearch = string.Empty;
        pendingFilter = string.Empty;
        tagFilters = [];
        enabledFilter = null;
        selectedCategory = null;
        collapsedCategories.Clear();
    }
    private bool MatchesProviderSearch(ProviderProfile provider) => string.IsNullOrWhiteSpace(providerSearch) ||
        provider.Name.Contains(providerSearch, StringComparison.OrdinalIgnoreCase) ||
        provider.Kind.ToString().Contains(providerSearch, StringComparison.OrdinalIgnoreCase) ||
        provider.Transport.ToString().Contains(providerSearch, StringComparison.OrdinalIgnoreCase) ||
        provider.GetModelDisplayName(provider.DefaultModel).Contains(providerSearch, StringComparison.OrdinalIgnoreCase) ||
        provider.BaseUrl.Contains(providerSearch, StringComparison.OrdinalIgnoreCase) ||
        provider.Tags.Any(tag => tag.Contains(providerSearch, StringComparison.OrdinalIgnoreCase));
    private string ResolveSelectedProviderStatus() => !View.State.ProviderId.HasValue ? "Draft provider profile."
        : SelectedProvider is { } provider ? ProviderProfilePresentation.BuildStatusText(provider)
        : "Provider is not loaded in the current catalog snapshot.";
}
