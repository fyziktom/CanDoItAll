using System.Collections.Concurrent;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Operations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Tests.Unit.LlmChats;

public sealed class LlmChatPromptAdmissionTests {
    [Fact]
    public async Task Concurrent_replay_and_changed_input_cannot_start_a_second_inspection_or_publish_before_approval() {
        var claims = new Claims();
        var firewall = new Firewall { Hold = true };
        var host = await LlmChatOperationHarness.CreateAsync(firewall: firewall, claims: claims);
        var request = host.CreateSendCommand(LlmChatOperationId.New(), "confidential fixture");
        var first = host.Service.SendAsync(request);
        try {
            await firewall.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(await host.Operations.TryGetAsync(request.OperationId));
            Assert.Equal(0, host.Engine.SendCount);
            Assert.DoesNotContain(request.Message, JsonSerializer.Serialize(claims.Current), StringComparison.Ordinal);
            Assert.Equal(LlmChatPromptClaimStatus.Inspecting, claims.Current.Status);
            var same = await host.Service.SendAsync(request);
            Assert.Equal(LlmChatErrorCodes.PromptAdmissionPending, Assert.Single(same.Errors).Code);
            var changed = await host.Service.SendAsync(request with { Message = "changed" });
            Assert.Equal(LlmChatErrorCodes.OperationIdConflict, Assert.Single(changed.Errors).Code);
            var foreign = await host.Service.SendAsync(request with {
                HistoryCaller = new(HistoryAuthenticationKind.ManagedCredential, new(Guid.NewGuid()))
            });
            Assert.Equal(LlmChatErrorCodes.ConversationNotFound, Assert.Single(foreign.Errors).Code);
        } finally {
            firewall.Release.TrySetResult();
        }
        var admission = await first;
        Assert.True(admission.IsSuccess);
        Assert.Equal(LlmChatPromptClaimStatus.Admitted, claims.Current.Status);
        Assert.Equal(claims.Current.RequestFingerprint, admission.Value!.Operation.RequestFingerprint);
        Assert.Equal(firewall.InspectionId, admission.Value.Operation.PromptInspectionId);
        Assert.Equal(firewall.Revision, admission.Value.Operation.PromptPolicyRevision);
        Assert.Equal(request.OperationId.Value, firewall.Operation);
        Assert.True((await host.Service.SendAsync(request)).Value!.Replayed);
        Assert.Equal(1, firewall.Probes);
    }

    [Fact]
    public async Task Denied_and_interrupted_admissions_cannot_be_automatically_reinspected() {
        foreach (var interrupt in new[] { false, true }) {
            var claims = new Claims();
            var firewall = new Firewall { Block = true, Hold = interrupt };
            var host = await LlmChatOperationHarness.CreateAsync(firewall: firewall, claims: claims);
            var request = host.CreateSendCommand(LlmChatOperationId.New(), "deny");
            using var stop = new CancellationTokenSource();
            var pending = host.Service.SendAsync(request, stop.Token);
            if (interrupt) {
                await firewall.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await stop.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            } else {
                Assert.True((await pending).IsFailure);
            }
            var repeated = await host.Service.SendAsync(request);
            Assert.Equal(interrupt ? LlmChatPromptClaimStatus.Uncertain : LlmChatPromptClaimStatus.Denied, claims.Current.Status);
            Assert.Equal(interrupt ? LlmChatErrorCodes.PromptReconciliationRequired :
                new PromptInspection(false, PromptVerdict.Risk).Code, Assert.Single(repeated.Errors).Code);
            if (interrupt) {
                claims.Items[request.OperationId] = claims.Current with {
                    Status = LlmChatPromptClaimStatus.Inspecting,
                    CreatedAtUtc = claims.Current.CreatedAtUtc.AddMinutes(-35)
                };
                var stale = await host.Service.SendAsync(request);
                Assert.Equal(LlmChatErrorCodes.PromptReconciliationRequired, Assert.Single(stale.Errors).Code);
                Assert.Equal(LlmChatPromptClaimStatus.Inspecting, claims.Current.Status);
            }
            Assert.Null(await host.Operations.TryGetAsync(request.OperationId));
            Assert.Equal(1, firewall.Probes);
            Assert.Equal(0, host.Engine.SendCount);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_approved_probe_without_publication_is_closed_and_cannot_replay_even_after_disabling(bool policyChanged) {
        var claims = new Claims();
        var firewall = new Firewall { Hold = true };
        var published = true;
        var host = await LlmChatOperationHarness.CreateAsync(firewall: firewall, claims: claims);
        var request = host.CreateSendCommand(LlmChatOperationId.New(), "input") with {
            CanStartNewTurn = (_, _) => Task.FromResult(published)
        };
        var first = host.Service.SendAsync(request);
        await firewall.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (policyChanged) {
            firewall.Revision++;
        } else {
            published = false;
        }
        firewall.Release.TrySetResult();
        var rejected = await first;
        Assert.Equal(policyChanged ? LlmChatErrorCodes.AuthorizationChanged : LlmChatErrorCodes.ConversationNotFound,
            Assert.Single(rejected.Errors).Code);
        Assert.Equal(LlmChatPromptClaimStatus.NotAdmitted, claims.Current.Status);
        Assert.Equal(firewall.InspectionId, claims.Current.InspectionId);
        published = true;
        foreach (var enabled in new[] { true, false }) {
            firewall.Enabled = enabled;
            var duplicate = await host.Service.SendAsync(request);
            Assert.Equal(LlmChatErrorCodes.AuthorizationChanged, Assert.Single(duplicate.Errors).Code);
        }
        Assert.Equal(1, firewall.Probes);
        Assert.Equal(0, host.Engine.SendCount);
        Assert.Null(await host.Operations.TryGetAsync(request.OperationId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stale_transcript_or_active_turn_is_refused_before_paid_inspection(bool active) {
        var firewall = new Firewall();
        var claims = new Claims();
        var host = await LlmChatOperationHarness.CreateAsync(firewall: firewall, claims: claims, turnState: new TurnState(active));
        var result = await host.Service.SendAsync(host.CreateSendCommand(LlmChatOperationId.New(), "input"));
        Assert.Equal(active ? LlmChatErrorCodes.ActiveTurnConflict : LlmChatErrorCodes.TranscriptRevisionConflict,
            Assert.Single(result.Errors).Code);
        Assert.Equal(0, firewall.Probes);
        Assert.Empty(claims.Items);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Revision_changed_at_pickup_or_after_queue_is_denied_even_if_originally_off(bool enabled, bool afterQueue) {
        var claims = new Claims();
        var firewall = new Firewall { Enabled = enabled };
        var host = await LlmChatOperationHarness.CreateAsync(firewall: firewall, claims: claims);
        var request = host.CreateSendCommand(LlmChatOperationId.New(), "input");
        var accepted = await host.Service.SendAsync(request);
        Assert.True(accepted.IsSuccess);
        Assert.Equal(enabled ? 1 : 0, firewall.Probes);
        Assert.Equal(enabled ? 1 : 0, claims.Items.Count);
        if (afterQueue) {
            host.Engine.BeforeTransfer = () => firewall.Revision++;
        } else {
            firewall.Revision++;
        }
        await host.DispatchAsync(request.OperationId);
        var stored = await host.Operations.TryGetAsync(request.OperationId);
        Assert.Equal(LlmChatOperationStatus.Failed, stored!.Status);
        Assert.Equal(LlmChatErrorCodes.AuthorizationChanged, stored.FailureCode);
        Assert.Null(stored.ProviderDispatchStartedAtUtc);
        Assert.Equal(0, host.Engine.SendCount);
        Assert.Empty(await host.Invocations.ListAsync(request.OperationId));
    }

    [Fact]
    public async Task Revoked_publication_after_queue_prevents_transport_without_repeating_the_inspection() {
        var authority = new Authority();
        var firewall = new Firewall();
        var host = await LlmChatOperationHarness.CreateAsync(firewall: firewall, claims: new Claims(), authority: authority);
        var request = host.CreateSendCommand(LlmChatOperationId.New(), "input") with {
            CanStartNewTurn = (_, _) => Task.FromResult(true)
        };
        Assert.True((await host.Service.SendAsync(request)).IsSuccess);
        host.Engine.BeforeTransfer = () => authority.Revoked = true;
        await host.DispatchAsync(request.OperationId);
        Assert.Equal(1, firewall.Probes);
        Assert.Equal(0, host.Engine.SendCount);
        Assert.Equal(LlmChatErrorCodes.AuthorizationChanged, (await host.Operations.TryGetAsync(request.OperationId))!.FailureCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Matching_authorization_is_reused_for_one_dispatch_and_one_replay(bool enabled) {
        var claims = new Claims();
        var firewall = new Firewall { Enabled = enabled };
        var host = await LlmChatOperationHarness.CreateAsync(firewall: firewall, claims: claims);
        host.Engine.BeforeTransfer = () => { };
        var request = host.CreateSendCommand(LlmChatOperationId.New(), "input");
        var result = await host.SendAndDispatchAsync(request);
        Assert.Equal(LlmChatOperationStatus.Succeeded, result.Value!.Operation.Status);
        Assert.True((await host.Service.SendAsync(request)).Value!.Replayed);
        Assert.Equal(1, host.Engine.SendCount);
        Assert.Equal(enabled ? 1 : 0, firewall.Probes);
        Assert.Equal(enabled ? 1 : 0, claims.Items.Count);
    }

    private sealed class TurnState(bool active) : ILlmChatTurnStateRepository {
        public Task<LlmChatConversationTurnState> LockAsync(LlmChatConversationId conversationId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new LlmChatConversationTurnState(true, active, false) { TranscriptRevision = 10 });
    }

    private sealed class Claims : ILlmChatPromptClaimRepository {
        public ConcurrentDictionary<LlmChatOperationId, LlmChatPromptClaim> Items { get; } = [];
        public LlmChatPromptClaim Current => Assert.Single(Items.Values);
        public Task<LlmChatPromptClaim?> TryGetAsync(LlmChatOperationId operationId, CancellationToken token) =>
            Task.FromResult(Items.GetValueOrDefault(operationId));
        public Task<LlmChatPromptClaim> ClaimAsync(LlmChatPromptClaim claim, CancellationToken token) =>
            Task.FromResult(Items.GetOrAdd(claim.OperationId, claim));
        public Task<bool> CompleteAsync(LlmChatPromptClaim claim, CancellationToken token) {
            var current = Items[claim.OperationId];
            return Task.FromResult(current.Status == LlmChatPromptClaimStatus.Inspecting &&
                current.ClaimId == claim.ClaimId && Items.TryUpdate(claim.OperationId, claim, current));
        }
    }

    private sealed class Authority : ILlmChatExecutionAuthority {
        public bool Revoked { get; set; }

        public ValueTask<HistoryCaller> ResolveOwnerAsync(LlmChatConversationId conversation, Guid ownerAccountId,
            CancellationToken token) => throw new NotSupportedException();

        public ValueTask RequireAsync(LlmChatOperation operation, LlmChatDefinitionId definition, bool protectedTransfer,
            CancellationToken token) => Revoked ? throw new UnauthorizedAccessException() : ValueTask.CompletedTask;
    }

    private sealed class Firewall : IPromptFirewall {
        public bool Enabled { get; set; } = true;
        public bool Hold { get; init; }
        public bool Block { get; init; }
        public int Revision { get; set; } = 7;
        public Guid InspectionId { get; } = Guid.NewGuid();
        public Guid? Operation { get; private set; }
        public int Probes { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Use the authorization contract.");

        public ValueTask RequireCurrentAsync(int revision, CancellationToken cancellationToken = default) =>
            revision == Revision ? ValueTask.CompletedTask : throw new UnauthorizedAccessException();

        public async ValueTask<PromptAuthorization> AuthorizeAsync(PromptChannel channel,
            Func<CancellationToken, ValueTask<PromptInput>> createInput, CancellationToken cancellationToken = default) {
            var expected = Revision;
            if (Enabled) {
                var input = await createInput(cancellationToken);
                await input.RevalidateAsync!(cancellationToken);
                Operation = input.OperationId;
                Probes++;
                Started.TrySetResult();
                if (Hold) {
                    await Release.Task.WaitAsync(cancellationToken);
                }
            }
            var inspection = Enabled
                ? new PromptInspection(!Block, Block ? PromptVerdict.Risk : PromptVerdict.Clear)
                : PromptInspection.Bypassed;
            return new(inspection, token => RequireCurrentAsync(expected, token)) {
                Revision = expected, InspectionId = Enabled ? InspectionId : null
            };
        }
    }
}
