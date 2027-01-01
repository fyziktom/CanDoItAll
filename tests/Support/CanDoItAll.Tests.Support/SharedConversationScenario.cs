using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Support;

public sealed record SharedConversationScenario(Project Project, Guid SummaryDefinition, Guid CloudProvider, Guid LocalProvider,
    Guid CloudAgent, Guid LocalAgent) {
    public const string CloudName = "Delivery coordinator";
    public const string CloudProviderName = "OpenAI for project conversations";
    public const string LocalName = "Quality reviewer";
    public const string CloudModel = OpenAiModelIds.Gpt6Luna;
    public const string LocalModel = "qwen3:4b";
    public const string KeyVariable = "OPENAI_API_KEY";

    public static bool ApplyVoiceDefaults(AgentVoiceSettings settings, ProviderProfile provider, bool initialize) {
        if (!ProviderLifecycleRules.IsPublicOpenAi(provider) || !provider.IsEnabled) {
            throw new InvalidOperationException("An enabled public OpenAI profile is required for the shared voice demo.");
        }
        var file = settings.SpeechToText;
        var live = settings.LiveSpeechToText;
        var output = settings.TextToSpeech;
        var seedInput = initialize && !file.IsEnabled && file.ProviderProfileId is null;
        var upgradeInput = file.IsEnabled && file.ProviderProfileId == provider.Id;
        var changed = false;
        if (settings.MicrophoneMode == AgentVoiceMicrophoneMode.AfterStop && !live.IsEnabled && live.ProviderProfileId is null &&
            file.DriverKind == AgentVoiceDriverKind.OpenAi && file.Model == AgentVoiceDefaults.OpenAiTranscriptionModel &&
            file.Prompt.Length == 0 && live.Prompt.Length == 0 && live.Language.Length == 0 &&
            (seedInput || upgradeInput) &&
            InferenceServices.Allows(provider, AgentProviderOperationKind.TranscribeRealtimeSpeech, AgentVoiceDefaults.OpenAiLiveTranscriptionModel)) {
            if (seedInput && InferenceServices.Allows(provider, AgentProviderOperationKind.TranscribeSpeech, file.Model)) {
                file.ProviderProfileId = provider.Id;
                file.IsEnabled = true;
            }
            live.IsEnabled = true;
            live.ProviderProfileId = provider.Id;
            live.Model = AgentVoiceDefaults.OpenAiLiveTranscriptionModel;
            live.Language = file.Language;
            settings.MicrophoneMode = AgentVoiceMicrophoneMode.Live;
            changed = true;
        }
        var seedOutput = initialize && !output.IsEnabled && output.ProviderProfileId is null &&
            output.DriverKind is AgentVoiceDriverKind.OpenAi or AgentVoiceDriverKind.OpenAiRealtime;
        var upgradeOutput = output.IsEnabled && output.ProviderProfileId == provider.Id &&
            output.DriverKind == AgentVoiceDriverKind.OpenAi && output.Model == AgentVoiceDefaults.OpenAiSpeechModel;
        if ((seedOutput || upgradeOutput) && output.Instructions.Length == 0 &&
            InferenceServices.Voices(provider, AgentProviderOperationKind.SynthesizeRealtimeSpeech, AgentVoiceDefaults.OpenAiRealtimeSpeechModel)
                .Contains(output.VoiceId)) {
            output.IsEnabled = true;
            output.DriverKind = AgentVoiceDriverKind.OpenAiRealtime;
            output.ProviderProfileId = provider.Id;
            output.Model = AgentVoiceDefaults.OpenAiRealtimeSpeechModel;
            output.ResponseFormat = AgentVoiceDefaults.WaveFormat;
            changed = true;
        }
        return changed;
    }

    public static string[] EditorScopes => [
        ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects,
        ApiAccessScopeNames.ReadAgents, ApiAccessScopeNames.ExecuteAgents,
        ApiAccessScopeNames.ReadLlmChats, ApiAccessScopeNames.ManageLlmChats, ApiAccessScopeNames.ExecuteLlmChats
    ];

    public static async Task<SharedConversationScenario> CreateAsync(IServiceProvider services, IReadOnlyList<Guid> editors, bool enableVoice = false) {
        var catalog = services.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var providers = await catalog.ListProvidersAsync();
        var agents = await catalog.ListAgentsAsync(includeTemplates: false);
        var secret = await CloudCredentialAsync(services.GetRequiredService<SecretService>());
        var cloud = await ProviderAsync(new ProviderProfileEditorModel {
            Name = CloudProviderName, Kind = ProviderKind.OpenAi, Transport = ProviderTransportKind.ChatCompletions,
            BaseUrl = "https://api.openai.com/v1", ApiKeyEnvironmentVariable = $"secret:{secret:D}", DefaultModel = CloudModel,
            SuggestedModels = [CloudModel], IsEnabled = true,
            ModelPrices = ProviderPricingDefaults.CreateDefaultEditorModels(ProviderKind.OpenAi, CloudModel)
                .Where(price => price.Model == CloudModel).ToList()
        });
        var local = await ProviderAsync(new ProviderProfileEditorModel {
            Name = "Ollama on this computer", Kind = ProviderKind.Ollama, Transport = ProviderTransportKind.ChatCompletions,
            BaseUrl = "http://127.0.0.1:11434", DefaultModel = LocalModel, SuggestedModels = [LocalModel],
            IsEnabled = true, SupportsStreaming = false, SupportsTools = false
        });
        var coordinator = await AgentAsync(CloudName, cloud, CloudModel, "Focus on decisions, dates and owners.");
        var reviewer = await AgentAsync(LocalName, local, LocalModel, "Check the risks and suggest one practical safeguard. /no_think");
        var definition = await DefinitionAsync(services.GetRequiredService<ILlmChatDefinitionApplicationService>(), cloud);
        await using var db = await services.GetRequiredService<IDbContextFactory<ProjectsDbContext>>().CreateDbContextAsync();
        var project = await ProjectAsync(db, editors);
        return new(project, definition, cloud, local, coordinator, reviewer);

        Task<Guid> ProviderAsync(ProviderProfileEditorModel model) {
            var existing = providers.SingleOrDefault(item => item.Name == model.Name);
            if (existing is null) {
                return catalog.SaveProviderAsync(model);
            }
            if (existing.Kind != model.Kind || existing.BaseUrl != model.BaseUrl || !existing.IsEnabled ||
                existing.DefaultModel != model.DefaultModel || existing.ApiKeyEnvironmentVariable != model.ApiKeyEnvironmentVariable) {
                throw new InvalidDataException("A different provider already uses the scenario name.");
            }
            return Task.FromResult(existing.Id);
        }

        Task<Guid> AgentAsync(string name, Guid provider, string model, string role) {
            var existing = agents.SingleOrDefault(item => item.Name == name);
            var instructions = "Answer only the explicit question. Keep exact milestone IDs, use the user's language, answer in at most two sentences. " + role;
            if (existing is null) {
                return catalog.SaveAgentAsync(new AgentEditorModel {
                    Name = name, ProviderProfileId = provider, Model = model, Status = AgentLifecycleStatus.Active, Instructions = instructions,
                    VoiceAccess = new() { CanUseVoiceMode = enableVoice }
                });
            }
            if (existing.ProviderProfileId != provider || existing.Model != model || existing.Instructions != instructions ||
                existing.Status != AgentLifecycleStatus.Active) {
                throw new InvalidDataException("A different agent already uses the scenario name.");
            }
            return Task.FromResult(existing.Id);
        }
    }

    private static async Task<Guid> CloudCredentialAsync(SecretService vault) {
        const string name = "Project conversation credential";
        var existing = (await vault.ListAsync()).SingleOrDefault(row => row.Name == name);
        if (existing is not null) {
            return existing.Kind == SecretKind.ApiKey && existing.Scope == "workspace"
                ? existing.Id : throw new InvalidDataException("A different secret already uses the scenario name.");
        }
        var key = Environment.GetEnvironmentVariable(KeyVariable);
        if (string.IsNullOrWhiteSpace(key)) {
            throw new InvalidOperationException("Set OPENAI_API_KEY to provision the project conversation provider.");
        }
        var created = await vault.SaveAsync(new SecretEditorModel {
            Name = name, Kind = SecretKind.ApiKey, SecretValue = key, Scope = "workspace"
        });
        return created.IsSuccess ? created.Value : throw new InvalidOperationException("The project credential could not be protected.");
    }

    private static async Task<Guid> DefinitionAsync(ILlmChatDefinitionApplicationService chats, Guid cloud) {
        const string name = "Project handover";
        var found = await chats.ListAsync(new(searchText: name));
        if (!found.IsSuccess) {
            throw new InvalidOperationException("Simple Chat definitions could not be read.");
        }
        var item = found.Value!.SingleOrDefault(row => row.Definition.Name == name);
        if (item is null) {
            var created = await chats.CreateAsync(new(name, "Summarize a reviewed selection of project messages.", "",
                "Write a concise handover in the conversation language. Keep exact milestone identifiers, confirmed dates, owners and unresolved risks. " +
                "Omit repetition. Use only the supplied records. Limit the result to 100 words.", cloud, CloudModel,
                new(), null, null, "Delivery decisions"));
            if (!created.IsSuccess) {
                throw new InvalidOperationException("The project handover definition could not be created.");
            }
            item = created.Value!;
        } else if (item.Revision.ProviderProfileId != cloud || item.Revision.Model != CloudModel ||
                   item.Definition.Status is not (LlmChatDefinitionStatus.Draft or LlmChatDefinitionStatus.Active)) {
            throw new InvalidDataException("A different chat already uses the scenario name.");
        }
        var definition = item.Definition;
        if (definition.Status != LlmChatDefinitionStatus.Active &&
            !(await chats.ChangeStatusAsync(new(definition.Id, LlmChatDefinitionStatus.Active, definition.ConcurrencyToken))).IsSuccess) {
            throw new InvalidOperationException("The project handover definition could not be activated.");
        }
        return definition.Id.Value;
    }

    private static async Task<Project> ProjectAsync(ProjectsDbContext db, IReadOnlyList<Guid> editors) {
        const string slug = "north-depot-pilot";
        var existing = await db.Set<Project>().SingleOrDefaultAsync(row => row.Slug == slug);
        if (existing is not null) {
            var assigned = await db.Set<ProjectMembership>().Where(row => row.ProjectId == existing.Id &&
                row.LifetimeId == existing.LifetimeId && row.Role == ProjectMemberRole.Editor).Select(row => row.AccountId).ToArrayAsync();
            if (!editors.ToHashSet().SetEquals(assigned)) {
                throw new InvalidDataException("A different project already uses the scenario slug.");
            }
            return existing;
        }
        var project = new Project { Name = "North depot pilot", Slug = slug };
        db.Add(project);
        foreach (var editor in editors) {
            db.Add(new ProjectMembership {
                ProjectId = project.Id, LifetimeId = project.LifetimeId, AccountId = editor, Role = ProjectMemberRole.Editor,
                Features = ProjectWorkspaceAccess.Defaults(ProjectMemberRole.Editor) | ProjectWorkspaceFeatures.Gantt | ProjectWorkspaceFeatures.EditSchedule
            });
        }
        await db.SaveChangesAsync();
        return project;
    }
}
