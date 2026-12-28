using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using Microsoft.AspNetCore.Components.Forms;

namespace CanDoItAll.AgentFramework.Providers.UI;

public sealed class ProviderEditorDraft {
    private readonly Dictionary<FieldIdentifier, long> revisions = [];
    private readonly ValidationMessageStore validation;
    private IReadOnlyList<string> synchronizedModels;
    private string suggestedModelsText;
    private string pendingTag = string.Empty;

    private ProviderEditorDraft(EditContext context) {
        Context = context;
        Model = (ProviderProfileEditorModel)context.Model;
        synchronizedModels = Model.SuggestedModels.ToArray();
        suggestedModelsText = string.Join(Environment.NewLine, synchronizedModels);
        validation = new(context);
        context.OnFieldChanged += (_, args) => {
            revisions[args.FieldIdentifier] = Revision(args.FieldIdentifier) + 1;
            if (args.FieldIdentifier.Equals(new FieldIdentifier(Model, nameof(Model.ConfigurationJson))) ||
                Model.Kind == ProviderKind.VoiceHttp && args.FieldIdentifier.FieldName is nameof(Model.BaseUrl) or nameof(Model.ApiKeyEnvironmentVariable)) {
                if (args.FieldIdentifier.FieldName != nameof(Model.ConfigurationJson)) {
                    ClearVoiceCatalog();
                }
                ValidateConfiguration();
            }
        };
        context.OnValidationRequested += (_, _) => ValidateConfiguration();
    }

    public ProviderProfileEditorModel Model { get; }
    public IReadOnlyList<string> DiscoveredModels { get; set; } = [];
    public string? DiscoverySummary { get; set; }
    public int RuntimeTabIndex { get; set; }
    public IReadOnlyList<VoiceCatalogModel> SpeechModels { get; set; } = [];
    public string? VoiceCatalogNotice { get; set; }
    private void ClearVoiceCatalog() {
        SpeechModels = [];
        VoiceCatalogNotice = null;
    }
    public bool HasExplicitServices {
        get {
            try {
                return InferenceServices.Read(Model.ConfigurationJson) is not null;
            } catch (JsonException) {
                return false;
            }
        }
    }
    public string ServiceSummary {
        get {
            if (HasExplicitServices && InferenceServices.Read(Model.ConfigurationJson) is { } config) {
                var models = config.Services.SelectMany(service => service.Models).Distinct(StringComparer.Ordinal).Count();
                return $"{config.Services.Length} enabled services · {models} distinct models";
            }
            return Model.SuggestedModels.Count == 1 ? "1 suggested model" : $"{Model.SuggestedModels.Count} suggested models";
        }
    }
    public bool IsNativeDecisionCandidate(string name) =>
        Model.Kind == ProviderKind.Ollama && DetectedDecisionModels.Contains(name, StringComparer.Ordinal) ||
        Model.Kind == ProviderKind.OpenAi && name == OpenAiModelIds.Gpt6Luna;

    public bool TryPrepareOpenAiStarter() {
        if (Model is not { Id: null, Kind: ProviderKind.OpenAi, Transport: ProviderTransportKind.Responses,
                Purpose: ProviderProfilePurpose.Chat, SuggestedModels.Count: 0 } ||
            !string.IsNullOrWhiteSpace(Model.DefaultModel) || string.IsNullOrWhiteSpace(Model.BaseUrl) ||
            !ProviderLifecycleRules.IsPublicEndpoint(Model.BaseUrl) ||
            !ProviderCatalogGrouping.TryRead(Model.ConfigurationJson, out _, out var hasOtherSettings) || hasOtherSettings ||
            OpenAiStarterServices.RecommendChat(DiscoveredModels) is not { } recommended) {
            return false;
        }
        Model.DefaultModel = recommended;
        Model.ConfigurationJson = OpenAiStarterServices.Configure(Model.ConfigurationJson, Model.BaseUrl.Trim(),
            Model.DefaultModel, DiscoveredModels);
        Model.SuggestedModels = [.. InferenceServices.Read(Model.ConfigurationJson)!.Services
            .Single(service => service.Operation == AgentProviderOperationKind.CompleteChat).Models];
        Notify(nameof(Model.DefaultModel));
        Notify(nameof(Model.SuggestedModels));
        Notify(nameof(Model.ConfigurationJson));
        return true;
    }

    public IReadOnlyList<string> DetectedDecisionModels { get; set; } = [];
    public EditContext Context { get; }
    public string PendingTag {
        get => pendingTag;
        set {
            pendingTag = value;
            Notify(nameof(PendingTag));
        }
    }
    public static ProviderEditorDraft For(EditContext context) {
        if (!context.Properties.TryGetValue(typeof(ProviderEditorDraft), out var value)) {
            value = new ProviderEditorDraft(context);
            context.Properties[typeof(ProviderEditorDraft)] = value;
        }
        return (ProviderEditorDraft)value;
    }

    public string SuggestedModelsText {
        get {
            if (!synchronizedModels.SequenceEqual(Model.SuggestedModels, StringComparer.Ordinal)) {
                synchronizedModels = Model.SuggestedModels.ToArray();
                suggestedModelsText = string.Join(Environment.NewLine, synchronizedModels);
            }
            return suggestedModelsText;
        }
        set {
            DiscoverySummary = null;
            suggestedModelsText = value;
            Model.SuggestedModels = value.Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            synchronizedModels = Model.SuggestedModels.ToArray();
            Notify(nameof(Model.SuggestedModels));
        }
    }

    public long Revision(FieldIdentifier field) => revisions.GetValueOrDefault(field);
    public IReadOnlyDictionary<FieldIdentifier, long> CaptureRevisions() => new Dictionary<FieldIdentifier, long>(revisions);
    public void Notify(string property) => Context.NotifyFieldChanged(new(Model, property));
    public async Task<bool> ValidateAsync() => await Context.ValidateAsync();

    public void ChangeKind(ProviderKind kind) {
        if (Model.Kind == kind) {
            return;
        }
        if (!ProviderCatalogGrouping.TryRead(Model.ConfigurationJson, out var category)) {
            ValidateConfiguration();
            return;
        }
        Model.Kind = kind;
        RuntimeTabIndex = 0;
        ClearVoiceCatalog();
        DiscoveredModels = [];
        DetectedDecisionModels = [];
        DiscoverySummary = null;
        Model.BaseUrl = string.Empty;
        Model.ApiKeyEnvironmentVariable = string.Empty;
        Model.DefaultModel = string.Empty;
        Model.ConfigurationJson = ProviderCatalogGrouping.Write("{}", category);
        Model.SuggestedModels = [];
        Model.ModelPrices = [];
        Model.ModelThinkingEffortCapabilities = [];
        Model.Tags = [];
        Model.IsPrivateProvider = ProviderPricingDefaults.IsPrivateProvider(kind);
        Model.Transport = kind switch {
            ProviderKind.VoiceHttp => ProviderTransportKind.Audio,
            ProviderKind.OpenAi or ProviderKind.AzureOpenAi => ProviderTransportKind.Responses,
            _ => ProviderTransportKind.ChatCompletions
        };
        if (kind == ProviderKind.VoiceHttp) {
            Model.Purpose = ProviderProfilePurpose.Voice;
            Model.ConfigurationJson = new VoiceHttpConfiguration().Write(Model.ConfigurationJson);
            Model.SupportsStreaming = false;
            Model.SupportsTools = false;
            Model.PreferFrameworkManagedChatHistory = false;
            if (Model.Id is null && Model.Name == "New OpenAI provider") {
                Model.Name = "New Voice HTTP provider";
            }
        } else if (Model.Purpose == ProviderProfilePurpose.Voice) {
            Model.Purpose = kind == ProviderKind.ComfyUi ? ProviderProfilePurpose.ImageGeneration : ProviderProfilePurpose.Chat;
        }
        Model.SupportsBackgroundResponses = false;
        Notify(nameof(Model.Kind));
        Notify(nameof(Model.ConfigurationJson));
    }

    public VoiceHttpConfiguration? VoiceHttp {
        get {
            if (Model.Kind != ProviderKind.VoiceHttp) {
                return null;
            }
            try {
                return VoiceHttpConfiguration.ReadDraft(Model.ConfigurationJson);
            } catch (JsonException) {
                return null;
            }
        }
    }

    internal static bool SupportsVoiceSettings(VoiceHttpProtocolDescriptor protocol, VoiceHttpConfiguration audio) =>
        (protocol.Transcription || audio.TranscriptionModel is null) &&
        (protocol.Speech || audio.SpeechModel is null && audio.Voices.Length == 0);

    public void ChangeVoiceHttp(Func<VoiceHttpConfiguration, VoiceHttpConfiguration> change) {
        if (VoiceHttp is not { } current) {
            return;
        }
        var next = change(current);
        if (!VoiceHttpProtocols.All.Any(protocol => protocol.Id == next.Protocol && SupportsVoiceSettings(protocol, next))) {
            return;
        }
        if (current.Protocol != next.Protocol || current.Authentication != next.Authentication) {
            ClearVoiceCatalog();
        }
        if (next.Authentication == VoiceHttpAuthentication.None && Model.ApiKeyEnvironmentVariable.Length != 0) {
            Model.ApiKeyEnvironmentVariable = string.Empty;
            Notify(nameof(Model.ApiKeyEnvironmentVariable));
        }
        Model.DefaultModel = next.TranscriptionModel ?? next.SpeechModel ?? string.Empty;
        Model.SuggestedModels = [];
        Model.ConfigurationJson = next.Write(Model.ConfigurationJson);
        Notify(nameof(Model.DefaultModel));
        Notify(nameof(Model.ConfigurationJson));
    }

    private void ValidateConfiguration() {
        validation.Clear();
        if (!string.IsNullOrWhiteSpace(Model.ConfigurationJson)) {
            try {
                InferenceServices.Read(Model.ConfigurationJson);
                ProviderCatalogGrouping.Read(Model.ConfigurationJson);
                InferenceDeployment.Validate(Model.ConfigurationJson);
                using var document = JsonDocument.Parse(Model.ConfigurationJson);
                if (document.RootElement.ValueKind != JsonValueKind.Object) {
                    validation.Add(new FieldIdentifier(Model, nameof(Model.ConfigurationJson)), "Configuration must be a JSON object.");
                } else if (Model.Kind == ProviderKind.VoiceHttp) {
                    VoiceHttpConfiguration.ReadDraft(Model.ConfigurationJson).Validate(Model.BaseUrl.Trim(), Model.ApiKeyEnvironmentVariable);
                } else if (document.RootElement.TryGetProperty(DecisionModelPolicy.PropertyName, out _)) {
                    DecisionModelPolicy.Read(Model.ConfigurationJson);
                }
            } catch (InvalidOperationException error) {
                validation.Add(new FieldIdentifier(Model, nameof(Model.ConfigurationJson)), error.Message);
            } catch (JsonException) {
                validation.Add(new FieldIdentifier(Model, nameof(Model.ConfigurationJson)), "Configuration must contain valid JSON. Your text is retained.");
            }
        }
        Context.NotifyValidationStateChanged();
    }

    public static ProviderProfileEditorModel Copy(ProviderProfileEditorModel source) => ProviderEditorModelSnapshot.Copy(source);

}
