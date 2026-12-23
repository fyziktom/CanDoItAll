using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Api;

internal sealed partial class WebPromptExperimentInvoker(WebCurrentPrincipalResolver principals, IPromptTestSuiteAccess owners,
    IProviderProfileRegistry providers, IProviderProfileService features, IPromptFirewall firewall,
    ILlmInvocationPort chat, IDecisionInvocationPort decisions, IRemoteChatBatchPort? batch = null)
    : IPromptExperimentInvoker, IPromptBatchInvoker {

    private readonly record struct RowAccess(WebCurrentPrincipal Principal, Func<CancellationToken, ValueTask> Verify) {
        public PromptCredential? Credential => !Principal.IsLocalOperator && Principal.Credential is { } credential
            ? new(credential.Id) : null;
    }

    public async Task<IReadOnlyList<PromptExperimentTarget>> TargetsAsync(CancellationToken token) {
        var identity = await RequireAsync(token);
        var profiles = await providers.ListProvidersAsync(token);
        var targets = PromptExperimentDetectors.Targets.Concat(profiles.SelectMany(Targets)).ToArray();
        if ((await RequireAsync(token)).Stamp != identity.Stamp) {
            throw new UnauthorizedAccessException();
        }
        return targets;
    }

    public async Task<PromptExperimentResponse> InvokeAsync(PromptExperimentInput input, CancellationToken token) {
        var principal = await RequireAsync(token);
        var route = input.Candidate.Target;
        async ValueTask CheckOwnerAsync(CancellationToken ct) {
            if (await owners.RequireAsync(true, ct) != input.Owner || (await RequireAsync(ct)).Stamp != principal.Stamp) {
                throw new UnauthorizedAccessException();
            }
            if (!route.Method.IsDetector()) {
                await ProfileAsync(route, ct);
            }
        }
        if (await owners.RequireAsync(true, token) != input.Owner) {
            throw new UnauthorizedAccessException();
        }
        if (route.Method.IsDetector() && !PromptExperimentDetectors.Targets.Contains(route)) {
            throw new PromptExperimentBlockedException();
        }
        var text = input.Input;
        List<LlmAttachment> images = [];
        if (input.Attachment is { } file) {
            if (file.MediaType == "text/plain") {
                text += "\n\n" + new UTF8Encoding(false, true).GetString(file.Data);
            } else if (route.Images && file.MediaType is "image/png" or "image/jpeg") {
                images.Add(new(file.MediaType == "image/png" ? "case.png" : "case.jpg", file.MediaType, file.Data));
            } else {
                throw new PromptExperimentBlockedException();
            }
        }
        var instruction = input.Candidate.Instruction;
        if (text.Length > route.MaximumTextLength) {
            throw new PromptExperimentBlockedException();
        }
        var access = new RowAccess(principal, CheckOwnerAsync);
        var permission = await InspectRowAsync(input, text, access, token);
        using var hold = ReserveOutput(permission);
        async ValueTask RevalidateAsync(CancellationToken ct) {
            await CheckOwnerAsync(ct);
            await RequireCurrentAsync(permission, ct);
        }
        Task<PromptExperimentResponse> ReleaseAsync(PromptExperimentResponse response) =>
            ReleaseOutputAsync(input.OperationId, response, permission, access, token);
        if (route.Method.IsDetector()) {
            await RevalidateAsync(token);
            return await ReleaseAsync(await PromptExperimentDetectors.EvaluateAsync(input.Candidate, text, token));
        }
        var profile = await ProfileAsync(route, token);
        if (input.MaxOutputTokens.HasValue && !route.SupportsBudget) {
            throw new PromptExperimentBlockedException();
        }
        var caller = new HistoryCaller(principal.IsLocalOperator ? HistoryAuthenticationKind.TrustedLocalOperator
            : principal.Credential is null ? HistoryAuthenticationKind.LegacyAuthenticated : HistoryAuthenticationKind.ManagedCredential,
            principal.Credential is null ? null : new ManagedCredentialId(principal.Credential.Id), principal.Issuer, principal.Subject,
            principal.IsLocalOperator ? "Local operator" : principal.Credential?.DisplayName);
        if (route.Method == PromptExperimentMethod.Chat) {
            List<LlmMessage> messages = [];
            if (!string.IsNullOrWhiteSpace(instruction)) {
                messages.Add(new(LlmMessageRole.System, instruction));
            }
            messages.Add(new(LlmMessageRole.User, text));
            var correlation = input.OperationId.ToString("N");
            var result = await chat.InvokeAsync(new(profile, route.Model, messages, images,
                settings: input.MaxOutputTokens is { } limit ? new LlmModelSettings { MaxOutputTokens = limit } : null,
                timeout: TimeSpan.FromMinutes(5), correlationId: correlation) {
                SingleAttempt = true,
                RequireCompleteResponse = true,
                MetadataOnly = true,
                RevalidateAsync = RevalidateAsync,
                History = HistoryInvocationContext.Create(HistoryWorkload.Batch, caller, correlationId: correlation)
            }, token);
            var usage = result.Usage;
            if (input.MaxOutputTokens.HasValue) {
                var actual = usage == LlmUsage.Zero ? null : RemoteBatchPolicy.ActualSynchronousCostUsd(profile,
                    route.Model, usage.InputTokens, usage.CachedInputTokens, usage.OutputTokens);
                return await ReleaseAsync(Response(result.ResponseText, null, usage, actual));
            }
            var tariff = ProviderExecutionPricing.Freeze(profile.Id, route.Model, profile.ModelPrices,
                profile.PricingSourceRevision ?? "unversioned-runtime-profile");
            var price = ProviderExecutionPricing.Evaluate(tariff,
                usage == LlmUsage.Zero ? null : usage.InputTokens, usage.CachedInputTokens, null,
                usage == LlmUsage.Zero ? null : usage.OutputTokens, true);
            return await ReleaseAsync(Response(result.ResponseText, null, usage, price.Currency == "USD" ? price.Amount : null));
        }
        var protocol = route.Method switch {
            PromptExperimentMethod.Ollama => DecisionProtocol.Ollama,
            PromptExperimentMethod.OpenAI => DecisionProtocol.OpenAI,
            PromptExperimentMethod.StructuredChat => DecisionProtocol.StructuredChat,
            _ => throw new PromptExperimentBlockedException()
        };
        var target = new DecisionTarget(profile.Id, route.Model, protocol);
        DecisionResult decision;
        try {
            decision = await decisions.InvokeAsync(new(input.OperationId, target,
                text, [new("predicate", instruction!)], Attachments: images) {
                Caller = caller, Workload = HistoryWorkload.Batch, RevalidateAsync = RevalidateAsync,
                ConfirmPolicyAsync = RevalidateAsync
            }, token);
        } catch (DecisionInvocationException failure) when (failure.Delivery == DecisionDelivery.NotSent) {
            throw new PromptExperimentNotSentException();
        }
        if (decision.OperationId != input.OperationId || decision.Target != target ||
            decision.Answers is not [{ Id: "predicate", Kind: DecisionQuestionKind.Predicate, Probability: { } probability }]) {
            throw new InvalidDataException("Unmatched decision result.");
        }
        return await ReleaseAsync(Response(probability >= input.Candidate.Threshold ? "yes" : "no", probability, decision.Usage,
            decision.Currency == "USD" ? decision.Cost : null));
    }

    private static PromptOutputReservation? ReserveOutput(PromptAuthorization permission) {
        if (!permission.Inspection.Allowed) {
            throw new PromptExperimentBlockedException();
        }
        return permission.OutputMode == PromptOutputMode.Enforce
            ? PromptOutputReservation.TryAcquire() ?? throw new PromptExperimentBlockedException()
            : null;
    }

    private async Task<PromptExperimentResponse> ReleaseOutputAsync(Guid operationId, PromptExperimentResponse response,
        PromptAuthorization permission, RowAccess access, CancellationToken token) {
        try {
            await access.Verify(token);
            await permission.RequireCurrentAsync(token);
            if (permission.OutputMode == PromptOutputMode.None) {
                return response;
            }
            var numeric = response.Probability.HasValue || response.RiskScore.HasValue;
            var text = numeric ? JsonSerializer.Serialize(new { response.Text, response.Probability, response.RiskScore }) : response.Text;
            var release = await firewall.AuthorizeOutputAsync(new(PromptChannel.Experiment, text) {
                OperationId = operationId, ParentInspectionId = permission.InspectionId, IsBackground = true,
                RevalidateAsync = access.Verify, Credential = access.Credential
            }, numeric ? PromptOutputKind.Decision : PromptOutputKind.Text, permission.Revision, token);
            if (!release.Inspection.Allowed) {
                throw new PromptExperimentBlockedException(response);
            }
            await access.Verify(token);
            await release.RequireCurrentAsync(token);
            return response;
        } catch (Exception error) when (error is PromptPolicyUnavailableException or UnauthorizedAccessException
            or PromptExperimentBlockedException { Billing: null }) {
            throw new PromptExperimentBlockedException(response);
        }
    }

    private ValueTask<PromptAuthorization> InspectRowAsync(PromptExperimentInput input, string text,
        RowAccess access, CancellationToken token) {
        return firewall.AuthorizeAsync(PromptChannel.Experiment, () => {
            var instruction = input.Candidate.Instruction;
            var content = string.IsNullOrWhiteSpace(instruction) ? text : instruction + "\n\n" + text;
            return new PromptInput(PromptChannel.Experiment, content, HasAttachments: input.Attachment is not null) {
                OperationId = input.OperationId,
                IsBackground = true,
                RevalidateAsync = access.Verify, Credential = access.Credential
            };
        }, token);
    }

    private static async ValueTask RequireCurrentAsync(PromptAuthorization permission, CancellationToken token) {
        try {
            await permission.RequireCurrentAsync(token);
        } catch (PromptPolicyUnavailableException) {
            throw new PromptExperimentBlockedException();
        }
    }

    private static PromptExperimentResponse Response(string text, double? probability, LlmUsage usage, decimal? cost) =>
        new(text, probability, usage == LlmUsage.Zero ? null : usage.InputTokens,
            usage == LlmUsage.Zero ? null : usage.OutputTokens, cost);

    private async Task<WebCurrentPrincipal> RequireAsync(CancellationToken token) {
        try {
            var principal = await principals.ResolveAsync(token);
            if (!principal.IsLocalOperator) {
                await principals.RequireScopeAsync(principal, ApiAuthorizationPolicies.ExecuteLlmChats, ApiAccessScopeNames.ExecuteLlmChats, token);
            }
            return principal;
        } catch (WebCurrentPrincipalDeniedException) {
            throw new UnauthorizedAccessException("Provider execution permission required.");
        }
    }

    private async Task<ProviderProfile> ProfileAsync(PromptExperimentTarget route, CancellationToken token) {
        var profile = await providers.GetProviderAsync(route.ProviderId, token);
        return profile is not null && Targets(profile).Contains(route) ? profile : throw new PromptExperimentBlockedException();
    }

    private IEnumerable<PromptExperimentTarget> Targets(ProviderProfile profile) {
        if (!profile.IsEnabled || profile.Purpose != ProviderProfilePurpose.Chat || profile.IsSourceManaged) {
            yield break;
        }
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
            profile.Id, profile.Kind, profile.BaseUrl, profile.Transport, profile.ConfigurationJson,
            profile.ConnectorPluginKey, profile.PricingSourceRevision, profile.ModelPrices
        })));
        var bindings = DecisionModelPolicy.Targets(profile);
        foreach (var model in profile.SuggestedModels.Prepend(profile.DefaultModel).Distinct(StringComparer.Ordinal)) {
            if (DecisionModelPolicy.ValidModel(model) && profile.ModelSelectionConstraint?.Allows(model) != false &&
                DecisionModelPolicy.SupportsChat(profile, model)) {
                var bounded = RemoteBatchPolicy.Supports(profile, model);
                yield return new(profile.Id, profile.Name, model, PromptExperimentMethod.Chat, fingerprint,
                    features.ResolveFeatureMatrixForModel(profile, model).SupportsVision, LlmMessage.MaximumTextLength,
                    SupportsOpenAiBatch: bounded && batch is not null, SupportsBudget: bounded, PriceRevision: bounded ? RemoteBatchPolicy.PriceRevision : null);
            }
        }
        foreach (var target in bindings) {
            var method = target.Protocol switch {
                DecisionProtocol.Ollama => PromptExperimentMethod.Ollama,
                DecisionProtocol.OpenAI => PromptExperimentMethod.OpenAI,
                DecisionProtocol.StructuredChat => PromptExperimentMethod.StructuredChat,
                _ => throw new InvalidOperationException("Unsupported decision route.")
            };
            yield return new(profile.Id, profile.Name, target.Model, method, fingerprint,
                DecisionModelPolicy.Resolve(profile, target)?.SupportsImages == true,
                SupportsBudget: IsFreeLocalDecision(profile, target));
        }
    }
}
