using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.SharedKernel;
using CanDoItAll.Web.Infrastructure;

namespace CanDoItAll.Web.Collaboration;

internal sealed class PersonalConversationAgents(PersonalConversationAccounts accounts, IAgentFrameworkWorkspaceService workspace,
    IProviderRuntimeProfileSource profiles, IAgentChatLauncher launcher, ILlmInvocationPort model,
    IPromptFirewall firewall, ILogger<PersonalConversationAgents> log) : IConversationAgentRuntime {
    internal static readonly HistoryCaller Caller = new(HistoryAuthenticationKind.TrustedLocalOperator,
        Subject: LocalOperatorAuthenticationStateProvider.ActorId, DisplayName: "Local operator");

    internal static bool CanAsk(AgentDefinition agent, ProviderProfile? provider) =>
        agent is { IsTemplate: false, Status: AgentLifecycleStatus.Active } && agent.Id != Guid.Empty &&
        provider is { IsEnabled: true, Purpose: ProviderProfilePurpose.Chat } && agent.ProviderProfileId == provider.Id &&
        InferenceServices.Allows(provider, AgentProviderOperationKind.CompleteChat, agent.Model) &&
        DecisionModelPolicy.SupportsChat(provider, agent.Model);

    public async Task<IReadOnlyList<ConversationAgent>> AvailableAsync(CancellationToken token) {
        await accounts.RequireCurrentAsync(token);
        var providers = (await profiles.ListProvidersAsync(token)).ToDictionary(item => item.Id);
        var agents = (await workspace.ListAgentsAsync(false, token))
            .Where(agent => agent.ProviderProfileId is { } id && CanAsk(agent, providers.GetValueOrDefault(id)))
            .OrderBy(agent => agent.Name, StringComparer.OrdinalIgnoreCase).ThenBy(agent => agent.Id)
            .Select(agent => new ConversationAgent(agent.Id, agent.Name,
                $"{agent.RoleTitle} {agent.Summary} {string.Join(' ', agent.Tags)}", agent.AvatarImageUrl)).ToArray();
        await accounts.RequireCurrentAsync(token);
        return agents;
    }

    private async Task<(AgentDefinition Agent, ProviderProfile Provider)> RequireAsync(Guid id, CancellationToken token) {
        await accounts.RequireCurrentAsync(token);
        var agent = (await workspace.ListAgentsAsync(false, token)).SingleOrDefault(item => item.Id == id);
        if (agent?.ProviderProfileId is not { } providerId ||
            await profiles.GetProviderAsync(providerId, token) is not { } provider || !CanAsk(agent, provider)) {
            throw new ConversationRejectedException("This agent or its chat provider is no longer available.");
        }
        await accounts.RequireCurrentAsync(token);
        return (agent, provider);
    }

    public async Task<(AgentVoiceAccessSettings, HistoryCaller, Guid?, DateTimeOffset)> VoiceAccessAsync(Guid agentId, CancellationToken token) {
        var (agent, provider) = await RequireAsync(agentId, token);
        return (AgentVoiceAccessMetadata.Read(agent.ConfigurationJson), Caller, provider.Id, agent.UpdatedAtUtc);
    }

    public async Task<IReadOnlyList<ConversationSessionChoice>> HistoryAsync(Guid agentId, CancellationToken token) {
        await RequireAsync(agentId, token);
        var history = await workspace.GetChatAgentWorkspaceAsync(agentId, cancellationToken: token);
        await RequireAsync(agentId, token);
        return history.Sessions.Where(item => item.AgentId == agentId && item.MessageCount > 0)
            .OrderByDescending(item => item.UpdatedAtUtc).ThenBy(item => item.Id).Take(CollaborationListWindow.Size)
            .Select(item => new ConversationSessionChoice(item.Id, item.Title)).ToArray();
    }

    private async Task<ChatSessionRecord> ReadSessionAsync(Guid agentId, Guid sessionId, CancellationToken token) {
        await RequireAsync(agentId, token);
        var history = await workspace.GetChatAgentWorkspaceAsync(agentId, sessionId, token);
        await RequireAsync(agentId, token);
        return history.SelectedSession is { } session && session.Id == sessionId && session.AgentId == agentId
            ? session : throw new ConversationRejectedException("The source chat is unavailable.");
    }

    public async Task<IReadOnlyList<ConversationExcerpt>> AnswersAsync(Guid agentId, Guid sessionId, CancellationToken token, int? before = null) =>
        Excerpts(await ReadSessionAsync(agentId, sessionId, token), before);

    internal static IReadOnlyList<ConversationExcerpt> Excerpts(ChatSessionRecord chat, int? before) {
        var answers = new Queue<ConversationExcerpt>();
        var index = 0;
        string? question = null;
        foreach (var message in chat.Messages) {
            if (index >= before) {
                break;
            }
            if (message.Role == ChatMessageRole.User) {
                question = message.Content;
            } else if (message.Role == ChatMessageRole.Assistant && question is not null) {
                if (message.ToolEvidenceOwnership is null && !string.IsNullOrWhiteSpace(message.Content)) {
                    answers.Enqueue(new(chat.AgentId, chat.Id, message.Id, index++, message.Content, question));
                    if (answers.Count > CollaborationListWindow.Size) {
                        answers.Dequeue();
                    }
                }
                question = null;
            }
        }
        return answers.Reverse().ToArray();
    }

    public async Task OpenOwnAsync(Guid agentId, Guid sessionId, CancellationToken token) {
        await ReadSessionAsync(agentId, sessionId, token);
        await launcher.OpenChatAsync(agentId, sessionId, token);
    }

    public async Task<ConversationSuggestion> AskAsync(Guid agentId, string prompt, Guid operationId, Func<Task> revalidate,
        CancellationToken token, IReadOnlyList<LlmAttachment>? attachments = null) {
        var (agent, provider) = await RequireAsync(agentId, token);
        var messages = new List<LlmMessage> { new(LlmMessageRole.System, agent.Instructions) };
        if (attachments is { Count: > 0 }) {
            foreach (var text in attachments.Where(file => file.ContentType == AgentPromptFile.Text)) {
                messages.Add(new(LlmMessageRole.User, AgentPromptFile.TextPart(text.Name, text.Bytes.AsSpan())));
            }
            attachments = attachments.Where(file => file.ContentType != AgentPromptFile.Text).ToArray();
            if (provider is { Kind: ProviderKind.OpenAi, Transport: ProviderTransportKind.ChatCompletions } &&
                attachments.Any(file => file.ContentType is AgentPromptFile.Word or AgentPromptFile.Presentation)) {
                throw new ConversationRejectedException("Use an OpenAI Responses agent for Word or PowerPoint documents.");
            }
        }
        messages.Add(new(LlmMessageRole.User, prompt));
        var inspection = string.Join("\n\n", messages.Select(message => message.Text));
        if (string.IsNullOrWhiteSpace(prompt) || operationId == Guid.Empty ||
            inspection.Length > PromptInput.MaximumCharacters) {
            throw new ConversationRejectedException("Check the question and the length of the selected conversation.");
        }
        async ValueTask CheckAccessAsync(CancellationToken current) {
            await revalidate();
            var (latest, service) = await RequireAsync(agentId, current);
            if (latest.UpdatedAtUtc != agent.UpdatedAtUtc || latest.Model != agent.Model ||
                latest.Instructions != agent.Instructions || service.Id != provider.Id ||
                service.RuntimeGeneration != provider.RuntimeGeneration || service.BaseUrl != provider.BaseUrl ||
                service.Kind != provider.Kind || service.Transport != provider.Transport ||
                service.ConfigurationJson != provider.ConfigurationJson ||
                service.ApiKeyEnvironmentVariable != provider.ApiKeyEnvironmentVariable) {
                throw new ConversationRejectedException("The agent or provider changed. Review your request again.");
            }
        }

        await CheckAccessAsync(token);
        var permission = await firewall.AuthorizeAsync(PromptChannel.AgentChat,
            () => new(PromptChannel.AgentChat, inspection, agentId, HasAttachments: attachments is { Count: > 0 }) {
                OperationId = operationId, RevalidateAsync = CheckAccessAsync
            }, token);
        if (!permission.Inspection.Allowed) {
            throw new ConversationRejectedException(permission.Inspection.Message);
        }
        async ValueTask VerifyAsync(CancellationToken current) {
            await CheckAccessAsync(current);
            await permission.RequireCurrentAsync(current);
        }
        var request = new LlmInvocationRequest(provider, agent.Model,
            messages, attachments: attachments,
            timeout: TimeSpan.FromMinutes(3), correlationId: operationId.ToString("N")) {
                History = new(new(operationId), HistoryWorkload.Agent, Caller),
                RevalidateAsync = VerifyAsync
            };
        LlmInvocationResult reply;
        try {
            await VerifyAsync(token);
            reply = await model.InvokeAsync(request, token);
        } catch (LlmInvocationException failure) {
            log.LogWarning("Local conversation request {OperationId} for agent {AgentId}, provider {ProviderId} failed ({Kind}).",
                operationId, agentId, provider.Id, failure.Kind);
            throw new ConversationRejectedException("The agent did not return a response. Check provider access and usage before retrying.");
        }
        await VerifyAsync(token);
        if (permission.OutputMode != PromptOutputMode.None) {
            var release = await firewall.AuthorizeOutputAsync(new(PromptChannel.AgentChat, reply.ResponseText, agentId) {
                OperationId = operationId, ParentInspectionId = permission.InspectionId, RevalidateAsync = VerifyAsync
            }, PromptOutputKind.Text, permission.Revision, token);
            if (!release.Inspection.Allowed) {
                throw new ConversationRejectedException(release.Inspection.Message);
            }
            await VerifyAsync(token);
            await release.RequireCurrentAsync(token);
        }
        var usage = reply.Usage;
        var tokens = (long)usage.InputTokens + usage.OutputTokens;
        decimal? cost = tokens > 0 && ProviderPricingCalculator.TryCalculate(provider.Name, reply.Model,
            usage.InputTokens, usage.CachedInputTokens, usage.OutputTokens, provider.ModelPrices, out var price) ? price.TotalUsd : null;
        return new(reply.ResponseText, tokens, cost);
    }
}
