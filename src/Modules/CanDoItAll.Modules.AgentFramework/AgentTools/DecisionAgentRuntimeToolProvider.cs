using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Capabilities.Abstractions;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Tooling;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using DecisionResult = CanDoItAll.AgentFramework.Llm.Abstractions.DecisionResult;
using DecisionRequest = CanDoItAll.AgentFramework.Llm.Abstractions.DecisionRequest;
using static CanDoItAll.AgentFramework.Core.ToolCapabilityMetadataFactory;

namespace CanDoItAll.Modules.AgentFramework;

public static class DecisionToolPolicy {
    public const string Evaluate = "decision_evaluate";

    public static IReadOnlyList<ToolCapabilityMetadata> Capabilities { get; } = Array.AsReadOnly<ToolCapabilityMetadata>([
        Mutation(Evaluate, ToolCapabilitySideEffectKind.ExternalAction,
            StaticRequirement(ProcessOperationContractNames.ExecuteExternalAction),
            effects: new([ProcessOperationContractNames.ExternalActionControlled], canExecuteExternalAction: true)) with {
            OperationClassifications = Classifications(CapabilityOperationClassification.ExternalAction),
            ProtectRuntimeStateOnExport = true,
            BusinessArgumentRetentionScheme = "decision-approval-redacted-v1"
        }
    ]);
}

public sealed record AgentDecisionToolResult(Guid OperationId, DecisionTarget Target, bool Answer, double Probability,
    decimal? Cost, string? Currency) : IAgentToolInvocationResultEvidence {
    AgentToolInvocationOutcome IAgentToolInvocationResultEvidence.Outcome => AgentToolInvocationOutcome.Succeeded;
    AgentToolEffectState IAgentToolInvocationResultEvidence.EffectState => AgentToolEffectState.Committed;
    string IAgentToolInvocationResultEvidence.FailureCode => string.Empty;
    string IAgentToolInvocationResultEvidence.SafeMessage => string.Empty;
    bool IAgentToolInvocationResultEvidence.CanRetryWithCorrectedInput => false;
}

public sealed class DecisionAgentRuntimeToolProvider(
    IProviderRuntimeProfileSource profiles, IDecisionInvocationPort decisions, IPromptFirewall firewall,
    IAgentCatalogReadLeaseStore catalog, IAgentProviderCredentialResolver credentials, ILogger<DecisionAgentRuntimeToolProvider> logger,
    IAgentToolAdmissionVerifier? admissions = null, IAgentExecutionAuthorityResolver? authority = null) : IAgentRuntimeToolProvider {
    private const string QuestionId = "predicate";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) {
        Converters = { new JsonStringEnumConverter<DecisionProtocol>() }
    };

    public int Order => 955;

    public AgentRuntimeToolProviderDescriptor Descriptor { get; } = new(
        "decision.runtime-tools", "Decision model", "Evaluates a predicate using an agent's approved model.",
        ["decision", "agent-framework"],
        [AgentRuntimeToolProviderPurpose.InteractiveChat, AgentRuntimeToolProviderPurpose.GovernedProcessAutomation,
            AgentRuntimeToolProviderPurpose.AutoApprovedNonInteractive]);

    public ValueTask<IReadOnlyList<AITool>> CreateToolsAsync(AgentRuntimeToolProviderContext context, CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        if (Access(context) is not { } access) {
            return ValueTask.FromResult<IReadOnlyList<AITool>>([]);
        }
        var tool = AIFunctionFactory.Create(
            (string prompt, string question, CancellationToken token = default) => EvaluateAsync(context, access, prompt, question, token),
            new AIFunctionFactoryOptions {
                Name = DecisionToolPolicy.Evaluate,
                Description = "Evaluate a yes/no question about a supplied text using your configured decision model. Pass the text as prompt and the criterion as question. Returns the probability of yes and a boolean at 0.5. A call can incur charges. Do not retry uncertain calls.",
                MarshalResult = static (value, _, _) => ValueTask.FromResult(value)
            });
        return ValueTask.FromResult<IReadOnlyList<AITool>>([tool]);
    }

    public IReadOnlyList<AgentRuntimeToolMetadata> GetToolMetadata(AgentRuntimeToolProviderContext context) =>
        Access(context) is { } access ? [new(Descriptor.ProviderKey, DecisionToolPolicy.Evaluate,
            AgentRuntimeToolOperationKind.Mutation, true, Descriptor.DomainTags) {
            AuthorizeResultDisclosureAsync = (result, token) => AuthorizeResultAsync(context, access, result, token)
        }] : [];

    private static AgentDecisionToolAccess? Access(AgentRuntimeToolProviderContext context) {
        if (context.Agent is not { IsTemplate: false, Status: AgentLifecycleStatus.Active, Permissions.CanUseTools: true } ||
            context.Governance is { } governance && (!governance.MutationAllowed || governance.AgentId != context.Agent.Id ||
                governance.AllowedOperations.Count > 0 && !governance.AllowedOperations.Contains(DecisionToolPolicy.Evaluate))) {
            return null;
        }
        var access = AgentDecisionToolMetadata.Read(context.Agent.ConfigurationJson);
        return access.Target is null ? null : access;
    }

    private async Task<AgentDecisionToolResult> EvaluateAsync(AgentRuntimeToolProviderContext context, AgentDecisionToolAccess access,
        string prompt, string question, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > DecisionQuestionPolicy.MaximumInputLength || prompt.Contains('\0') ||
            string.IsNullOrWhiteSpace(question) || question.Length > DecisionQuestionPolicy.MaximumText || question.Contains('\0')) {
            throw AgentToolInputValidationException.Create("Supply a nonempty text and one yes/no question within the model limits.");
        }
        var operation = Guid.NewGuid();
        var target = access.Target!;
        var delivery = DecisionDelivery.NotSent;
        try {
            if (context.ToolInventoryOnly) {
                throw Denied();
            }
            var (provider, binding) = await RequireBindingAsync(access, token);
            await RevalidateAsync(token);
            var authorization = await firewall.AuthorizeAsync(PromptChannel.Decision, () => new(PromptChannel.Decision, question + "\n\n" + prompt,
                AgentId: context.Agent.Id, ProjectId: context.Governance?.SourceProjectLifetime?.ProjectId) {
                OperationId = operation, RevalidateAsync = RevalidateAsync
            }, token);
            var inspection = authorization.Inspection;
            if (!inspection.Allowed) {
                throw new ToolFailure(inspection.Code, inspection.Message, AgentToolEffectState.NotCommitted);
            }
            async ValueTask VerifyAsync(CancellationToken ct) {
                await RevalidateAsync(ct);
                await authorization.RequireCurrentAsync(ct);
            }
            var request = new DecisionRequest(operation, target, prompt, [new(QuestionId, question)]) {
                Workload = HistoryWorkload.Agent,
                RequireLocal = !access.AllowExternal,
                ExpectedBinding = binding,
                ConfirmPolicyAsync = VerifyAsync, RevalidateAsync = VerifyAsync
            };
            DecisionResult result;
            using (var preparation = credentials is IAgentProviderCredentialDispatchScopeFactory factory
                ? await factory.PrepareAsync([provider], token)
                : null) {
                using var scope = preparation?.BeginScope();
                try {
                    result = await decisions.InvokeAsync(request, token);
                    delivery = DecisionDelivery.ResponseReceived;
                } catch (Exception error) {
                    delivery = error is DecisionInvocationException failure ? failure.Delivery : DecisionDelivery.DeliveryUnknown;
                    throw;
                }
            }
            if (result.OperationId != operation || result.Target != target ||
                result.Answers is not [{ Id: QuestionId, Kind: DecisionQuestionKind.Predicate, Probability: { } probability }] ||
                !double.IsFinite(probability) || probability is < 0 or > 1) {
                throw new DecisionInvocationException(DecisionFailureKind.InvalidResponse);
            }
            await RequireBindingAsync(access, token);
            await RevalidateAsync(token);
            await authorization.RequireCurrentAsync(token);
            logger.LogInformation("Decision {OperationId} completed for agent {AgentId} using provider {ProviderId} ({Protocol}).",
                operation, context.Agent.Id, target.ProviderProfileId, target.Protocol);
            return new(operation, target, probability >= 0.5, probability, result.Cost, result.Currency);
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            throw;
        } catch (ToolFailure) {
            throw;
        } catch (Exception error) {
            logger.LogWarning("Decision {OperationId} for agent {AgentId} and provider {ProviderId} stopped ({Reason}).",
                operation, context.Agent.Id, target.ProviderProfileId, error is DecisionInvocationException rejected
                    ? rejected.Kind.ToString() : error.GetType().Name);
            throw delivery != DecisionDelivery.NotSent
                ? new ToolFailure("DecisionUnconfirmed", "No authorized answer was confirmed. Check usage before retrying.", AgentToolEffectState.Unknown)
                : new ToolFailure("DecisionUnavailable", "Check the agent's decision model and current permissions.", AgentToolEffectState.NotCommitted);
        }

        async ValueTask RevalidateAsync(CancellationToken ct) {
            await using var lease = await RequireAgentAsync(context, access, ct);
        }
    }

    private async ValueTask<IAsyncDisposable?> AuthorizeResultAsync(AgentRuntimeToolProviderContext context, AgentDecisionToolAccess access,
        AgentToolResultDisclosure disclosure, CancellationToken token) {
        if (context.AdmittedToolSession is null || disclosure.Payload.ToolName != DecisionToolPolicy.Evaluate) {
            throw Denied();
        }
        if (!disclosure.IsNoEffectTypedFailure) {
            var result = disclosure.Result.Deserialize<AgentDecisionToolResult>(Json);
            if (result?.Target != access.Target) {
                throw Denied();
            }
            await RequireBindingAsync(access, token);
        }
        return await RequireAgentAsync(context, access, token);
    }

    private async Task<(ProviderProfile Provider, DecisionModelBinding Binding)> RequireBindingAsync(AgentDecisionToolAccess access, CancellationToken token) {
        var provider = await profiles.GetProviderAsync(access.Target!.ProviderProfileId, token);
        return provider is not null && access.Resolve(provider) is { } binding ? (provider, binding) : throw Denied();
    }

    private async Task<IAgentCatalogReadLease> RequireAgentAsync(AgentRuntimeToolProviderContext context, AgentDecisionToolAccess access,
        CancellationToken token) {
        var profile = context.Governance?.DatabaseProfileId;
        if (context.AdmittedToolSession is { } reference) {
            if (admissions is null) {
                throw Denied();
            }
            var observed = await admissions.RequireSessionObservationAsync(reference, token);
            var session = observed.Session;
            if (session.AgentId != context.Agent.Id || session.Reference != reference ||
                profile.HasValue && profile != session.Profile.ProfileId) {
                throw Denied();
            }
            profile = session.Profile.ProfileId;
            if (reference.BackgroundSource is null) {
                if (authority is null || observed.TurnContext is null || observed.Governance is not { MutationAllowed: true } original ||
                    original.AuthorityId != reference.AuthorityId || context.Governance?.AuthorityId != original.AuthorityId ||
                    session.Purpose != AgentRuntimeContextPurpose.InteractiveChat || context.Purpose != AgentRuntimeToolProviderPurpose.InteractiveChat) {
                    throw Denied();
                }
                var current = await authority.ResolveAsync(AgentExecutionAuthorityResolutionRequest.FromCaptured(observed.TurnContext, original), token);
                if (!current.MutationAllowed || current.AgentId != context.Agent.Id || current.WorkspaceScope != original.WorkspaceScope ||
                    current.DatabaseProfileId != profile || current.DatabaseProfileGeneration != session.Profile.Generation ||
                    current.SourceProjectLifetime != original.SourceProjectLifetime ||
                    current.AllowedOperations.Count > 0 && !current.AllowedOperations.Contains(DecisionToolPolicy.Evaluate, StringComparer.OrdinalIgnoreCase)) {
                    throw Denied();
                }
            } else if (session.Purpose != AgentRuntimeContextPurpose.GovernedProcessAutomation ||
                context.Purpose != AgentRuntimeToolProviderPurpose.GovernedProcessAutomation) {
                throw Denied();
            }
        }
        var held = await catalog.AcquireAgentReadLeaseAsync(context.Agent.Id, token);
        try {
            if (profile is { } id && held.Scope != WorkspaceScopeDescriptor.Organization(id.ToString("N")) ||
                held.Agent is not { } actor || actor.Id != context.Agent.Id || Access(context with { Agent = actor }) != access) {
                throw Denied();
            }
            return held;
        } catch {
            await held.DisposeAsync();
            throw;
        }
    }

    private static AgentToolAdmissionException Denied() => new("decision.access-denied", "The original decision authority is unavailable.");

    private sealed class ToolFailure(string code, string message, AgentToolEffectState effect) : InvalidOperationException(message),
        IAgentToolFailureEffectEvidence {
        public string ErrorCode => code;
        public string SafeMessage => Message;
        public bool IsSafeToExpose => true;
        public bool CanRetryWithCorrectedInput => false;
        public AgentToolEffectState EffectState => effect;
    }
}
