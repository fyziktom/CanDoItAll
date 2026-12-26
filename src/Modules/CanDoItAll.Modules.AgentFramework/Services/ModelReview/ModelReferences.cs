using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Components;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers.UI;
using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Modules.AgentFramework.Pages.Navigation;
using CanDoItAll.Modules.Prompts;
using Operation = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;

namespace CanDoItAll.Modules.AgentFramework;

internal static class ModelReferences {
    private static string Editor(AgentsUrlState target) => AgentsUrlCodec.Instance.Href(AgentsUrlCodec.Path, target);

    public static IEnumerable<ModelReference> Profile(ProviderProfile profile) {
        var href = Editor(new() { Tab = AgentWorkspaceSection.Providers, ProviderId = profile.Id });
        if (profile.Kind == ProviderKind.VoiceHttp) {
            var voice = VoiceHttpConfiguration.Read(profile);
            if (voice.TranscriptionModel is { } stt) {
                yield return new(new(ModelUseKind.Profile, profile.Id, nameof(voice.TranscriptionModel)), profile.Name,
                    profile.Id, stt, Operation.TranscribeSpeech, profile.IsEnabled, false, href,
                    "This HTTP profile declares a recording model. Verify the service contract before changing the ID.");
            }
            if (voice.SpeechModel is { } tts) {
                yield return new(new(ModelUseKind.Profile, profile.Id, nameof(voice.SpeechModel)), profile.Name,
                    profile.Id, tts, Operation.SynthesizeSpeech, profile.IsEnabled, false, href,
                    "Review available voices and the response format with the service administrator.");
            }
            yield break;
        }
        if (InferenceServices.Read(profile.ConfigurationJson) is { } config) {
            foreach (var service in config.Services) {
                foreach (var model in service.Models) {
                    yield return new(new(ModelUseKind.Profile, profile.Id, $"{service.Operation}/{model}"), profile.Name,
                        profile.Id, model, service.Operation, profile.IsEnabled, false, href, service.DefaultModel == model
                            ? "Service default. Review all uses that inherit this selection before changing it."
                            : "Enabled for this service. Review pinned uses before removing the model.");
                }
            }
            yield break;
        }
        var origin = ProviderSeedOrigin.Read(profile) is { } seed
            ? $"Created from template {seed.Revision} with default {seed.DefaultModel}. "
            : "No recorded template origin. ";
        yield return new(new(ModelUseKind.Profile, profile.Id), profile.Name, profile.Id, profile.DefaultModel,
            profile.Purpose == ProviderProfilePurpose.ImageGeneration ? Operation.GenerateImage : Operation.CompleteChat,
            profile.IsEnabled, false, href, origin + "Changing this default affects inherited models. Review each dependent use before saving.");
    }

    public static IEnumerable<ModelReference> Agent(AgentDefinition agent, IReadOnlyList<ProviderProfile> providers) {
        var active = !agent.IsTemplate && agent.Status == AgentLifecycleStatus.Active;
        string Href(AgentEditorSection section) => Editor(new() {
            Tab = AgentWorkspaceSection.Agents, AgentId = agent.Id, AgentSection = section
        });
        yield return new(new(ModelUseKind.AgentChat, agent.Id), agent.Name, agent.ProviderProfileId,
            agent.Model, Operation.CompleteChat, active, true, Href(AgentEditorSection.Runtime),
            "Review tools, context limits and reasoning support. Changing this agent affects future calls, including workflow and process steps that use it.",
            active && !agent.SharesRemoteTemplate ? agent.UpdatedAtUtc : null);

        var voice = AgentVoiceAccessMetadata.Read(agent.ConfigurationJson);
        if (voice.Routing is { } routing) {
            foreach (var (label, route, speech) in new[] {
                (nameof(routing.Microphone), routing.Microphone, false),
                (nameof(routing.Files), routing.Files, false),
                (nameof(routing.Speech), routing.Speech, true)
            }) {
                if (route is { IsEnabled: true }) {
                    yield return new(new(ModelUseKind.AgentVoice, agent.Id, label), $"{agent.Name} · {label}",
                        route.ProviderProfileId, route.Model, route.Operation(speech), active && voice.CanUseVoiceMode,
                        true, Href(AgentEditorSection.Voice), "Review the protocol, language and voice before changing this route.",
                        VoiceDriver: route.DriverKind);
                }
            }
        }
        var image = AgentImageGenerationAccessMetadata.Read(agent.ConfigurationJson);
        if (image.CanGenerateImages) {
            var imageProvider = image.PreferredProviderProfileId ?? ImageGenerationProviderSelectionPolicy.ResolveDefault(
                providers, providers.FirstOrDefault(item => item.Id == agent.ProviderProfileId))?.Id;
            yield return new(new(ModelUseKind.AgentImages, agent.Id), agent.Name, imageProvider,
                image.DefaultModel, Operation.GenerateImage, active, true, Href(AgentEditorSection.Images),
                "This is the tool default. Individual image requests may override it.");
        }
        if (AgentDecisionToolMetadata.Read(agent.ConfigurationJson).Target is { } target) {
            yield return new(new(ModelUseKind.AgentDecision, agent.Id), agent.Name, target.ProviderProfileId,
                target.Model, Operation.Decide, active, false, Href(AgentEditorSection.Decisions),
                "Verify the exact approved protocol, endpoint and external data consent.", Decision: target.Protocol);
        }
    }

    public static IEnumerable<ModelReference> Voice(AgentVoiceSettings voice) {
        if (!voice.IsCompatible()) {
            throw new InvalidOperationException("The voice settings version is not supported.");
        }
        var href = Editor(new() { Tab = AgentWorkspaceSection.Voice });
        var recording = voice.SpeechToText;
        var live = voice.LiveSpeechToText;
        var playback = voice.TextToSpeech;
        yield return new(new(ModelUseKind.Recording, Guid.Empty), recording.DriverKind.ToString(),
            recording.ProviderProfileId, recording.Model, Operation.TranscribeSpeech, recording.IsEnabled,
            false, href, "Verify the recording language, format and data destination.", VoiceDriver: recording.DriverKind);
        yield return new(new(ModelUseKind.LiveMicrophone, Guid.Empty), live.DriverKind.ToString(),
            live.ProviderProfileId, live.Model, Operation.TranscribeRealtimeSpeech,
            live.IsEnabled && voice.MicrophoneMode == AgentVoiceMicrophoneMode.Live,
            false, href, "The live microphone streams audio to the selected Realtime service.", VoiceDriver: live.DriverKind);
        yield return new(new(ModelUseKind.Playback, Guid.Empty), $"{playback.DriverKind} · {playback.VoiceId}",
            playback.ProviderProfileId, playback.Model, playback.DriverKind == AgentVoiceDriverKind.OpenAiRealtime
                ? Operation.SynthesizeRealtimeSpeech : Operation.SynthesizeSpeech,
            playback.IsEnabled, false, href, "Choose a voice and verify the playback route separately from transcription.",
            VoiceDriver: playback.DriverKind);
    }

    public static ModelReference Component(LlmCallComponent component) =>
        new(new(ModelUseKind.Component, component.Id.Value), component.Name, component.ProviderProfileId,
            component.Model, component.ModelSettings.DecisionOnly.HasValue ? Operation.Decide :
                component.Modality == WorkflowModality.Vision ? Operation.AnalyzeImage : Operation.CompleteChat,
            true, false, WorkflowsUrlCodec.Path,
            "Review the component and its prompt. Existing workflow copies must be checked separately.",
            Decision: component.ModelSettings.DecisionOnly);

    public static ModelReference Process(ProcessModelUse use) =>
        new(new(ModelUseKind.Process, use.Definition, $"{use.Step}/{use.Revision}"), use.Name,
            use.Target.ProviderProfileId, use.Target.Model, Operation.Decide, use.Published, false, use.Href,
            $"Global process revision {use.Revision}. Review and publish any decision route change in the process editor.",
            Decision: use.Target.Protocol);

    public static IEnumerable<ModelReference> Firewall(PromptPolicy policy) {
        foreach (var (kind, rules) in new[] {
            (ModelUseKind.FirewallInput, policy.Rules),
            (ModelUseKind.FirewallOutput, policy.OutputRules ?? [])
        }) {
            foreach (var (position, rule) in rules.Index()) {
                if (rule.ProviderId is { } provider && rule.Model is { } model &&
                    rule.Detector is PromptDetector.Decision or PromptDetector.Cascade) {
                    yield return new(new(kind, policy.PublicationId ?? Guid.Empty, position.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        $"Policy {policy.Revision} · rule {position + 1}", provider, model, Operation.Decide,
                        policy.Enabled, false, null, "Only local decision targets are allowed. Use prompt firewall administration to simulate and publish a revised policy.",
                        Decision: DecisionProtocol.Ollama);
                }
            }
        }
    }

    public static IEnumerable<ModelReference> Workflow(WorkflowDefinition workflow, IReadOnlyDictionary<Guid, ModelReference> agents) {
        var active = workflow.Status == WorkflowLifecycleStatus.Active;
        var href = WorkflowsUrlCodec.DefinitionPath(workflow.Id.Value);
        foreach (var node in workflow.Graph.Nodes) {
            var settings = node.Settings;
            var name = $"{workflow.Name} / {node.Name} · {workflow.Status}";
            ModelUseKey Key(ModelUseKind kind) => new(kind, workflow.Id.Value, $"{workflow.VersionId.Value:D}/{node.Id.Value}");
            if (settings.ExecutorId == WorkflowExecutorIds.ImageGeneration) {
                var image = WorkflowExecutorJson.Deserialize<WorkflowImageGenerationExecutorSettings>(settings.ExecutorSettingsJson);
                yield return new(Key(ModelUseKind.WorkflowImage), name, image.ProviderProfileId, image.Model,
                    image.Operation == WorkflowImageGenerationOperation.Generate ? Operation.GenerateImage : Operation.EditImage,
                    active, true, href, "Verify the image service, operation, size and output format before publishing.");
            } else if (settings.ExecutorId == WorkflowExecutorIds.ImageAnalyze) {
                var analysis = WorkflowExecutorJson.Deserialize<WorkflowImageAnalyzeExecutorSettings>(settings.ExecutorSettingsJson);
                yield return new(Key(ModelUseKind.WorkflowImage), name, analysis.ProviderProfileId, analysis.Model,
                    Operation.AnalyzeImage, active, false, href, "Review vision support. A blank model can resolve dynamically at runtime.");
            } else if (node.Kind == WorkflowNodeKind.LlmCall) {
                yield return new(Key(ModelUseKind.Workflow), name, settings.ProviderProfileId, settings.Model,
                    settings.Decision is null ? Operation.CompleteChat : Operation.Decide, active, false, href,
                    $"Review node {node.Name} in the latest {workflow.Status} version. Saved copies and pinned runs remain on their original versions.",
                    Decision: settings.Decision?.Protocol, Dependency: settings.ComponentId is { } component
                        ? new(ModelUseKind.Component, component.Value) : null);
            } else if (node.Kind == WorkflowNodeKind.AgentStep && settings.AgentId is { } id && agents.TryGetValue(id, out var agent)) {
                yield return new(Key(ModelUseKind.WorkflowAgent), name, agent.ProviderId, agent.Stored, Operation.CompleteChat,
                    active && agent.Active, true, href, $"Indirect use through {agent.Name}. Verify any runtime overrides separately.",
                    Dependency: agent.Key);
            }
        }
    }

    public static ModelReference ScheduledProcess(ScheduledProcessUse use) {
        var process = Process(use.Process);
        return process with {
            Key = new(ModelUseKind.ScheduledProcess, use.Id, $"{use.Revision:D}/{process.Key.Owner:D}/{process.Key.Location}"),
            Name = $"{use.Name} / {process.Name}",
            Active = use.Enabled && process.Active,
            Dependency = process.Key,
            Guidance = $"Current executable revision {use.Process.Revision}. New occurrences resolve the current process and its pinned dependencies."
        };
    }

    public static ModelReference Schedule(ScheduledWorkflowTarget plan, ModelReference reference) => reference with {
        Key = new(ModelUseKind.ScheduledWorkflow, plan.Id, $"{plan.Revision:D}/{reference.Key.Owner:D}/{reference.Key.Location}"),
        Name = $"{plan.Name} / {reference.Name}",
        Href = plan.Href,
        Active = plan.Enabled && reference.Active,
        Dependency = reference.Dependency ?? reference.Key,
        Guidance = plan.Version is { } version
            ? $"Pinned workflow version {version.Value:D}. Saving a newer workflow version does not update this plan."
            : "Runs the latest active workflow version. Check the schedule before publishing a replacement."
    };

    public static ModelReference Chat(LlmChatDefinitionDetails chat) {
        var id = chat.Definition.Id.Value;
        var revision = chat.Revision;
        return new(new(ModelUseKind.SimpleChat, id), revision.Name, revision.ProviderProfileId, revision.Model,
            revision.Decision is null ? Operation.CompleteChat : Operation.Decide,
            chat.Definition.Status == LlmChatDefinitionStatus.Active, false,
            Editor(new() { Tab = AgentWorkspaceSection.SimpleChats, SimpleChat = new(SimpleChatWorkspaceView.Definitions, id, null) }),
            $"Revision {revision.Revision.Value}. A new revision affects new chats. Existing conversations remain pinned.",
            Decision: revision.Decision?.Protocol);
    }
}
