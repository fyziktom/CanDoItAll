using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Conversations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Operations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Runtime;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using Microsoft.Extensions.Logging.Abstractions;
using System.Reflection;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Tests.Unit.LlmChats;

public sealed class LlmChatOperationIdempotencyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Revoked_account_cannot_replay_an_admitted_turn_even_with_firewall_off(bool completed) {
        var access = new AccountAuthority();
        var host = await LlmChatOperationHarness.CreateAsync(firewall: new DisabledFirewall(), authority: access);
        var command = host.CreateSendCommand(LlmChatOperationId.New(), "hello") with {
            HistoryCaller = new(HistoryAuthenticationKind.ManagedCredential, new(Guid.NewGuid()), "issuer", "account"),
            CanStartNewTurn = (_, _) => Task.FromResult(true)
        };
        var admission = await host.Service.SendAsync(command);
        Assert.True(admission.IsSuccess);
        Assert.Null(admission.Value!.Operation.PromptInspectionId);
        if (completed) {
            await host.DispatchAsync(command.OperationId);
        }
        var replay = await host.Service.SendAsync(command);
        Assert.True(replay.IsSuccess && replay.Value!.Replayed);
        Assert.Equal(completed, replay.Value!.AssistantMessage is not null);
        access.Revoked = true;

        var denied = await host.Service.SendAsync(command);
        Assert.Equal(LlmChatErrorCodes.ConversationNotFound, Assert.Single(denied.Errors).Code);
        Assert.Equal(completed ? 1 : 0, host.Engine.SendCount);
        var saved = await host.Operations.TryGetAsync(command.OperationId);
        Assert.Equal(replay.Value.Operation, saved);
    }

    [Fact]
    public async Task An_operation_without_publication_metadata_still_requires_the_original_caller() {
        var host = await LlmChatOperationHarness.CreateAsync();
        var caller = new HistoryCaller(HistoryAuthenticationKind.ManagedCredential, new(Guid.NewGuid()), "issuer", "account");
        var command = host.CreateSendCommand(LlmChatOperationId.New(), "hello") with { HistoryCaller = caller };
        var sent = await host.SendAndDispatchAsync(command);
        Assert.True(sent.IsSuccess);
        host.Operations.Seed(sent.Value!.Operation with { RequiresPublication = null });
        var other = await host.Service.SendAsync(command with {
            HistoryCaller = new(HistoryAuthenticationKind.ManagedCredential, new(Guid.NewGuid()), "issuer", "another")
        });
        Assert.Equal(LlmChatErrorCodes.ConversationNotFound, Assert.Single(other.Errors).Code);
        var owner = await host.Service.SendAsync(command);
        Assert.True(owner.IsSuccess && owner.Value!.Replayed);
        Assert.Equal(sent.Value.AssistantMessage, owner.Value!.AssistantMessage);
        Assert.Equal(1, host.Engine.SendCount);
    }

    private sealed class AccountAuthority : ILlmChatExecutionAuthority {
        public bool Revoked { get; set; }

        public ValueTask<HistoryCaller> ResolveOwnerAsync(LlmChatConversationId conversation, Guid ownerAccountId,
            CancellationToken token) => throw new NotSupportedException();

        public ValueTask RequireAsync(LlmChatOperation operation, LlmChatDefinitionId definition, bool protectedTransfer,
            CancellationToken token) => Revoked ? throw new UnauthorizedAccessException() : ValueTask.CompletedTask;
    }

    private sealed class DisabledFirewall : IPromptFirewall {
        public ValueTask<PromptAuthorization> AuthorizeAsync(PromptChannel channel,
            Func<CancellationToken, ValueTask<PromptInput>> createInput, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PromptAuthorization(PromptInspection.Bypassed) { Revision = 1 });

        public ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Disabled protection must not inspect the message.");

        public ValueTask RequireCurrentAsync(int revision, CancellationToken cancellationToken = default) =>
            revision == 1 ? ValueTask.CompletedTask : throw new UnauthorizedAccessException();
    }

    [Fact]
    public async Task Withdrawing_api_availability_blocks_new_admissions_and_preserves_identical_replays() {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var accepted = harness.CreateSendCommand(LlmChatOperationId.New(), "First message");
        Assert.True((await harness.SendAndDispatchAsync(accepted)).IsSuccess);

        var closed = accepted with { CanStartNewTurn = (_, _) => Task.FromResult(false) };
        var replay = await harness.Service.SendAsync(closed);
        Assert.True(replay.IsSuccess);
        Assert.True(replay.Value!.Replayed);
        var newId = LlmChatOperationId.New();
        var fresh = await harness.Service.SendAsync(closed with { OperationId = newId });
        Assert.Equal(LlmChatErrorCodes.ConversationNotFound, Assert.Single(fresh.Errors).Code);
        Assert.Null(await harness.Operations.TryGetAsync(newId));
        Assert.Equal(1, harness.Engine.SendCount);
    }

    [Fact]
    public async Task Known_admission_commit_preserves_its_operation_and_replay_never_dispatches_a_second_turn() {
        var harness = await LlmChatOperationHarness.CreateAsync(suppliedUnitOfWork: new CommittedAdmissionWarningUnit());
        var command = harness.CreateSendCommand(LlmChatOperationId.New(), "Committed message");
        var warning = await Assert.ThrowsAsync<LlmChatCommittedException<CanDoItAll.SharedKernel.Result<LlmChatOperationDetails>>>(() => harness.Service.SendAsync(command));
        Assert.True(warning.Accepted.IsSuccess);
        Assert.Equal(command.OperationId, warning.Accepted.Value!.Operation.Id);
        Assert.Equal(command.ConversationId, warning.Accepted.Value.Operation.ConversationId);
        Assert.NotNull((await harness.Operations.TryGetAsync(command.OperationId))!.TurnAdmittedAtUtc);
        Assert.Equal(0, harness.Engine.SendCount);

        var recovered = await harness.SendAndDispatchAsync(command);

        Assert.True(recovered.IsSuccess);
        Assert.Equal(command.OperationId, recovered.Value!.Operation.Id);
        Assert.Equal(LlmChatOperationStatus.Succeeded, recovered.Value.Operation.Status);
        Assert.Equal(1, harness.Engine.SendCount);
    }

    private sealed class CommittedAdmissionWarningUnit : ILlmChatUnitOfWork {
        private readonly InlineLlmChatUnitOfWork inner = new();
        private int depth;
        private bool fail = true;
        public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default) {
            depth++;
            try {
                var accepted = await inner.ExecuteAsync(operation, cancellationToken);
                if (depth == 1 && fail) {
                    fail = false;
                    throw new LlmChatCommittedException<T>(accepted, new IOException("Private admission notification failure."));
                }
                return accepted;
            } finally {
                depth--;
            }
        }
        public void RegisterPostCommit(Action callback) => inner.RegisterPostCommit(callback);
    }

    [Fact]
    public async Task Committed_replay_succeeds_without_an_available_executor()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        var caller = new HistoryCaller(HistoryAuthenticationKind.ManagedCredential, new(Guid.NewGuid()), "issuer", "client");
        var command = harness.CreateSendCommand(operationId, "hello") with { HistoryCaller = caller };
        var first = await harness.SendAndDispatchAsync(command);
        Assert.Equal(caller, first.Value!.Operation.HistoryCaller);
        var invocationCount = (await harness.Invocations.ListAsync(operationId)).Count;
        harness.ExecutorRegistration.Dispose();

        var replay = await harness.Service.SendAsync(command);

        Assert.True(first.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.True(replay.Value!.Replayed);
        Assert.Equal(LlmChatOperationStatus.Succeeded, replay.Value.Operation.Status);
        Assert.Equal(1, harness.Engine.SendCount);
        Assert.Equal(invocationCount, (await harness.Invocations.ListAsync(operationId)).Count);
    }

    [Fact]
    public async Task New_operation_still_requires_an_available_executor()
    {
        var harness = await LlmChatOperationHarness.CreateAsync(executorAvailable: false);
        var command = harness.CreateSendCommand(LlmChatOperationId.New(), "hello");

        var result = await harness.Service.SendAsync(command);

        Assert.True(result.IsFailure);
        Assert.Equal(LlmChatErrorCodes.DispatcherUnavailable, Assert.Single(result.Errors).Code);
        Assert.Null(await harness.Operations.TryGetAsync(command.OperationId));
        Assert.Equal(0, harness.Engine.SendCount);
    }

    [Fact]
    public async Task Different_fingerprint_still_conflicts_without_dispatch()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        await harness.SendAndDispatchAsync(harness.CreateSendCommand(operationId, "first"));
        harness.ExecutorRegistration.Dispose();

        var result = await harness.Service.SendAsync(harness.CreateSendCommand(operationId, "different"));

        Assert.True(result.IsFailure);
        Assert.Equal(LlmChatErrorCodes.OperationIdConflict, Assert.Single(result.Errors).Code);
        Assert.Equal(1, harness.Engine.SendCount);
    }

    [Fact]
    public async Task Same_id_and_request_replays_without_a_second_provider_dispatch()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        var command = harness.CreateSendCommand(operationId, "hello");

        var first = await harness.SendAndDispatchAsync(command);
        var replay = await harness.Service.SendAsync(command);

        Assert.True(first.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Succeeded, replay.Value!.Operation.Status);
        Assert.Equal(first.Value!.AssistantMessage, replay.Value.AssistantMessage);
        Assert.Equal(1, harness.Engine.SendCount);
    }

    [Fact]
    public async Task Same_id_with_a_different_request_conflicts_before_dispatch()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        await harness.SendAndDispatchAsync(harness.CreateSendCommand(operationId, "first"));

        var conflict = await harness.Service.SendAsync(harness.CreateSendCommand(operationId, "different"));

        Assert.True(conflict.IsFailure);
        Assert.Equal(LlmChatErrorCodes.OperationIdConflict, Assert.Single(conflict.Errors).Code);
        Assert.Equal(1, harness.Engine.SendCount);
    }

    [Fact]
    public async Task Operation_replay_cannot_retarget_project_attribution()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        var firstScope = WorkspaceScopeDescriptor.Project(Guid.NewGuid().ToString("D"));
        var otherScope = WorkspaceScopeDescriptor.Project(Guid.NewGuid().ToString("D"));
        var command = harness.CreateSendCommand(operationId, "hello", firstScope);

        var first = await harness.SendAndDispatchAsync(command);
        var conflict = await harness.Service.SendAsync(
            harness.CreateSendCommand(operationId, "hello", otherScope));

        Assert.True(first.IsSuccess);
        Assert.Equal(firstScope, first.Value!.Operation.AttributionScope);
        Assert.True(conflict.IsFailure);
        Assert.Equal(LlmChatErrorCodes.OperationIdConflict, Assert.Single(conflict.Errors).Code);
        Assert.Equal(1, harness.Engine.SendCount);
    }

    [Fact]
    public async Task Same_id_and_request_replays_after_the_conversation_is_archived()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var command = harness.CreateSendCommand(LlmChatOperationId.New(), "hello");
        var first = await harness.SendAndDispatchAsync(command);
        var conversation = await harness.Conversations.TryGetAsync(harness.ConversationId);
        Assert.NotNull(conversation);
        harness.Conversations.Seed(new LlmChatConversation(
            conversation.Id,
            conversation.DefinitionId,
            conversation.DefinitionRevision,
            conversation.Title,
            LlmChatConversationStatus.Archived,
            conversation.Origin,
            conversation.CreatedAtUtc,
            conversation.UpdatedAtUtc,
            conversation.ConcurrencyToken + 1));

        var replay = await harness.Service.SendAsync(command);

        Assert.True(first.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Succeeded, replay.Value!.Operation.Status);
        Assert.Equal(1, harness.Engine.SendCount);
    }
}

public sealed class LlmChatOperationDispatchClaimTests
{
    [Fact]
    public async Task Admission_is_rejected_when_no_dispatcher_executor_is_available()
    {
        var harness = await LlmChatOperationHarness.CreateAsync(executorAvailable: false);
        var command = harness.CreateSendCommand(LlmChatOperationId.New(), "hello");

        var result = await harness.Service.SendAsync(command);

        Assert.True(result.IsFailure);
        Assert.Equal(LlmChatErrorCodes.DispatcherUnavailable, Assert.Single(result.Errors).Code);
        Assert.Null(await harness.Operations.TryGetAsync(command.OperationId));
        Assert.Equal(0, harness.Engine.SendCount);
    }

    [Fact]
    public async Task Concurrent_same_request_has_one_atomic_dispatch_claim_winner()
    {
        var harness = await LlmChatOperationHarness.CreateAsync(blockDispatch: true);
        var command = harness.CreateSendCommand(LlmChatOperationId.New(), "hello");

        var first = await harness.Service.SendAsync(command);
        var dispatch = harness.DispatchAsync(command.OperationId);
        await harness.Engine.DispatchStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var replay = await harness.Service.SendAsync(command);

        Assert.True(replay.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Running, replay.Value!.Operation.Status);
        Assert.Equal(1, harness.Engine.SendCount);

        harness.Engine.ReleaseDispatch();
        await dispatch;
        Assert.True(first.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Succeeded, (await harness.Service.GetAsync(command.OperationId)).Value!.Operation.Status);
    }

    [Fact]
    public async Task Durable_dispatch_started_evidence_never_redispatches_on_retry()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        harness.Operations.Seed(harness.CreateOperation(
            operationId,
            LlmChatOperationStatus.Running) with
        {
            TurnAdmittedAtUtc = harness.Now,
            ProviderDispatchStartedAtUtc = harness.Now
        });

        var replay = await harness.Service.SendAsync(harness.CreateSendCommand(operationId, "hello"));
        await harness.DispatchAsync(operationId);
        var recovered = await harness.Service.GetAsync(operationId);

        Assert.True(replay.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Running, replay.Value!.Operation.Status);
        Assert.Equal(LlmChatOperationStatus.RecoveryRequired, recovered.Value!.Operation.Status);
        Assert.Equal(0, harness.Engine.SendCount);
    }
}

public sealed class LlmChatExecutionLeaseTests
{
    [Fact]
    public async Task Live_lease_allows_only_one_owner()
    {
        var context = CreateContext();

        var first = await context.Service.TryClaimAsync(context.OperationId, LlmChatExecutionOwnerId.New());
        var second = await context.Service.TryClaimAsync(context.OperationId, LlmChatExecutionOwnerId.New());

        Assert.True(first.Claimed);
        Assert.False(second.Claimed);
        Assert.Equal(1, first.Lease!.Value.Epoch);
    }

    [Fact]
    public async Task Expired_pre_dispatch_lease_is_reclaimed_with_a_new_epoch()
    {
        var context = CreateContext();
        var first = await context.Service.TryClaimAsync(context.OperationId, LlmChatExecutionOwnerId.New());
        context.Time.Advance(TimeSpan.FromSeconds(2));

        var second = await context.Service.TryClaimAsync(context.OperationId, LlmChatExecutionOwnerId.New());

        Assert.True(first.Claimed);
        Assert.True(second.Claimed);
        Assert.Equal(2, second.Lease!.Value.Epoch);
    }

    [Fact]
    public async Task Expired_post_dispatch_lease_requires_recovery_and_is_not_reclaimed()
    {
        var context = CreateContext();
        var first = await context.Service.TryClaimAsync(context.OperationId, LlmChatExecutionOwnerId.New());
        var claimed = first.Operation!;
        var dispatchStarted = claimed with
        {
            ProviderDispatchStartedAtUtc = context.Time.GetUtcNow(),
            DispatchPhase = LlmChatDispatchPhase.ProviderDispatchStarted,
            ConcurrencyToken = claimed.ConcurrencyToken + 1
        };
        Assert.True(await context.Operations.TryReplaceOwnedAsync(
            dispatchStarted,
            claimed.ConcurrencyToken,
            first.Lease!.Value,
            context.Time.GetUtcNow()));
        context.Time.Advance(TimeSpan.FromSeconds(2));

        var second = await context.Service.TryClaimAsync(context.OperationId, LlmChatExecutionOwnerId.New());

        Assert.False(second.Claimed);
        Assert.True(second.Recovered);
        Assert.Equal(LlmChatOperationStatus.RecoveryRequired, second.Operation!.Status);
    }

    [Fact]
    public async Task Queued_age_expires_without_provider_dispatch()
    {
        var context = CreateContext(new LlmChatExecutionLeaseOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(100),
            HeartbeatInterval = TimeSpan.FromMilliseconds(100),
            LeaseDuration = TimeSpan.FromSeconds(1),
            MaximumQueuedAge = TimeSpan.FromMinutes(1),
            MaximumOperationDuration = TimeSpan.FromMinutes(2)
        });
        context.Time.Advance(TimeSpan.FromMinutes(1));

        var claim = await context.Service.TryClaimAsync(context.OperationId, LlmChatExecutionOwnerId.New());
        var stored = await context.Operations.TryGetAsync(context.OperationId);

        Assert.False(claim.Claimed);
        Assert.True(claim.Recovered);
        Assert.Equal(LlmChatOperationStatus.Failed, stored!.Status);
        Assert.Equal(LlmChatErrorCodes.QueueAgeExceeded, stored.FailureCode);
        Assert.Null(stored.ProviderDispatchStartedAtUtc);
    }

    [Fact]
    public async Task Operation_duration_after_dispatch_becomes_evidence_safe_outcome()
    {
        var context = CreateContext(new LlmChatExecutionLeaseOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(100),
            HeartbeatInterval = TimeSpan.FromMilliseconds(100),
            LeaseDuration = TimeSpan.FromSeconds(1),
            MaximumQueuedAge = TimeSpan.FromMilliseconds(100),
            MaximumOperationDuration = TimeSpan.FromMilliseconds(200)
        });
        var first = await context.Service.TryClaimAsync(context.OperationId, LlmChatExecutionOwnerId.New());
        var claimed = first.Operation!;
        var dispatchStarted = claimed with
        {
            ProviderDispatchStartedAtUtc = context.Time.GetUtcNow(),
            DispatchPhase = LlmChatDispatchPhase.ProviderDispatchStarted,
            ConcurrencyToken = claimed.ConcurrencyToken + 1
        };
        Assert.True(await context.Operations.TryReplaceOwnedAsync(
            dispatchStarted,
            claimed.ConcurrencyToken,
            first.Lease!.Value,
            context.Time.GetUtcNow()));
        context.Time.Advance(TimeSpan.FromSeconds(2));

        var second = await context.Service.TryClaimAsync(context.OperationId, LlmChatExecutionOwnerId.New());
        var stored = await context.Operations.TryGetAsync(context.OperationId);

        Assert.False(second.Claimed);
        Assert.True(second.Recovered);
        Assert.Equal(LlmChatOperationStatus.RecoveryRequired, stored!.Status);
        Assert.Equal(LlmChatErrorCodes.OperationDurationExceeded, stored.FailureCode);
        Assert.Equal(1, stored.ExecutionEpoch);
    }

    private static LeaseTestContext CreateContext(LlmChatExecutionLeaseOptions? configuredOptions = null)
    {
        var now = new DateTimeOffset(2026, 8, 14, 12, 0, 0, TimeSpan.Zero);
        var time = new ManualTimeProvider(now);
        var operations = new InMemoryLlmChatOperationRepository();
        var operationId = LlmChatOperationId.New();
        operations.Seed(new LlmChatOperation(
            operationId,
            LlmChatConversationId.New(),
            LlmChatOperationKind.SendTurn,
            new LlmChatRequestFingerprint(new string('e', 64)),
            1,
            LlmChatOperationStatus.Pending,
            now,
            0)
        {
            TurnAdmittedAtUtc = now
        });
        var options = configuredOptions ?? new LlmChatExecutionLeaseOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(100),
            HeartbeatInterval = TimeSpan.FromMilliseconds(100),
            LeaseDuration = TimeSpan.FromSeconds(1)
        };
        var unitOfWork = new InlineLlmChatUnitOfWork();
        var scope = new LlmChatOperationScopeAccessor();
        return new LeaseTestContext(
            operationId,
            operations,
            time,
            new LlmChatExecutionLeaseService(
                operations,
                unitOfWork,
                 options,
                 time,
                 LlmChatOperationEventTestFactory.Create(operations, unitOfWork, scope, time),
                 NullLogger<LlmChatExecutionLeaseService>.Instance));
    }

    private sealed record LeaseTestContext(
        LlmChatOperationId OperationId,
        InMemoryLlmChatOperationRepository Operations,
        ManualTimeProvider Time,
        LlmChatExecutionLeaseService Service);
}

public sealed class LlmChatOperationCancellationTests
{
    [Fact]
    public async Task Cancellation_racing_registration_disposal_is_no_throw_and_durable()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        await harness.Service.SendAsync(harness.CreateSendCommand(operationId, "hello"));
        var registration = harness.Cancellations.Register(operationId, CancellationToken.None);
        using var callbackEntered = new ManualResetEventSlim();
        using var releaseCallback = new ManualResetEventSlim();
        using var callback = registration.CancellationToken.Register(() =>
        {
            callbackEntered.Set();
            releaseCallback.Wait(TimeSpan.FromSeconds(5));
        });
        var notification = Task.Run(() => harness.Cancellations.RequestCancellation(operationId));
        Assert.True(callbackEntered.Wait(TimeSpan.FromSeconds(5)));
        var disposal = Task.Run(registration.Dispose);
        releaseCallback.Set();

        var raceException = await Record.ExceptionAsync(async () => await Task.WhenAll(notification, disposal));
        var result = await harness.Service.CancelAsync(operationId);

        Assert.Null(raceException);
        Assert.True(result.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.CancellationRequested, result.Value!.Operation.Status);
        Assert.NotNull(result.Value.Operation.CancellationRequestedAtUtc);
    }

    [Fact]
    public async Task Throwing_live_cancellation_callback_cannot_override_durable_result()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        await harness.Service.SendAsync(harness.CreateSendCommand(operationId, "hello"));
        using var registration = harness.Cancellations.Register(operationId, CancellationToken.None);
        using var callback = registration.CancellationToken.Register(
            static () => throw new InvalidOperationException("observer failure"));

        var result = await harness.Service.CancelAsync(operationId);

        Assert.True(result.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.CancellationRequested, result.Value!.Operation.Status);
        Assert.NotNull(result.Value.Operation.CancellationRequestedAtUtc);
    }

    [Fact]
    public async Task Cancellation_is_persisted_and_reaches_the_current_execution()
    {
        var harness = await LlmChatOperationHarness.CreateAsync(blockUntilCancelled: true);
        var operationId = LlmChatOperationId.New();
        await harness.Service.SendAsync(harness.CreateSendCommand(operationId, "hello"));
        var dispatch = harness.DispatchAsync(operationId);
        await harness.Engine.DispatchStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var requested = await harness.Service.CancelAsync(operationId);
        await dispatch;
        var completed = await harness.Service.GetAsync(operationId);

        Assert.True(requested.IsSuccess);
        Assert.NotNull(requested.Value!.Operation.CancellationRequestedAtUtc);
        Assert.True(completed.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Cancelled, completed.Value!.Operation.Status);
        Assert.False(harness.Cancellations.IsRegistered(operationId));
    }

    [Fact]
    public async Task Cancellation_committed_before_finalization_prevents_success()
    {
        var harness = await LlmChatOperationHarness.CreateAsync(blockDispatch: true);
        var operationId = LlmChatOperationId.New();
        await harness.Service.SendAsync(harness.CreateSendCommand(operationId, "hello"));
        var dispatch = harness.DispatchAsync(operationId);
        await harness.Engine.DispatchStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var requested = await harness.Service.CancelAsync(operationId);
        harness.Engine.ReleaseDispatch();
        await dispatch;
        var completed = await harness.Service.GetAsync(operationId);

        Assert.True(requested.IsSuccess);
        Assert.True(completed.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Cancelled, completed.Value!.Operation.Status);
        Assert.Null(completed.Value.AssistantMessage);
        Assert.True(completed.Value.Operation.CancellationGeneration > 0);
    }
}

public sealed class LlmChatStreamingOperationPipelineTests
{
    [Fact]
    public async Task Partial_provider_failure_compensates_turn_without_committing_assistant_message()
    {
        var harness = await LlmChatOperationHarness.CreateAsync(failAfterPartial: true);
        var operationId = LlmChatOperationId.New();

        var result = await harness.SendAndDispatchAsync(
            harness.CreateSendCommand(operationId, "hello"));
        var turn = await harness.Engine.InspectTurnAsync(harness.ConversationId, operationId);

        Assert.True(result.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Failed, result.Value!.Operation.Status);
        Assert.Equal(LlmChatErrorCodes.ProviderUnavailable, result.Value.Operation.FailureCode);
        Assert.NotNull(turn);
        Assert.False(turn.HasExactActiveTurn);
        Assert.Null(turn.Assistant);
        Assert.Equal(1, harness.Engine.AbandonCount);
    }
}

public sealed class LlmChatOperationExecutorSupervisionTests
{
    [Fact]
    public async Task Heartbeat_failure_cancels_and_drains_started_provider()
    {
        var harness = await LlmChatOperationHarness.CreateAsync(
            blockUntilCancelled: true,
            heartbeatFailure: new InvalidOperationException("heartbeat unavailable"));
        var operationId = LlmChatOperationId.New();
        await harness.Service.SendAsync(harness.CreateSendCommand(operationId, "hello"));

        await harness.DispatchAsync(operationId).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(harness.Engine.DispatchCancelled.Task.IsCompletedSuccessfully);
        Assert.False(harness.Cancellations.IsRegistered(operationId));
        Assert.Single(await harness.Invocations.ListAsync(operationId));
    }

    [Fact]
    public async Task Provider_failure_during_heartbeat_failure_is_observed_once()
    {
        var harness = await LlmChatOperationHarness.CreateAsync(
            blockUntilCancelled: true,
            heartbeatFailure: new InvalidOperationException("heartbeat and observation unavailable"));
        var operationId = LlmChatOperationId.New();
        await harness.Service.SendAsync(harness.CreateSendCommand(operationId, "hello"));

        var exception = await Record.ExceptionAsync(
            () => harness.DispatchAsync(operationId).WaitAsync(TimeSpan.FromSeconds(5)));
        var result = await harness.Service.GetAsync(operationId);

        Assert.Null(exception);
        Assert.True(result.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Cancelled, result.Value!.Operation.Status);
        Assert.Single(await harness.Invocations.ListAsync(operationId));
    }

    [Fact]
    public async Task Shutdown_cancels_and_drains_provider_before_scope_release()
    {
        var harness = await LlmChatOperationHarness.CreateAsync(blockUntilCancelled: true);
        var operationId = LlmChatOperationId.New();
        await harness.Service.SendAsync(harness.CreateSendCommand(operationId, "hello"));
        using var shutdown = new CancellationTokenSource();
        var dispatch = harness.DispatchAsync(operationId, shutdown.Token);
        await harness.Engine.DispatchStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        shutdown.Cancel();
        await dispatch.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(harness.Engine.DispatchCancelled.Task.IsCompletedSuccessfully);
        Assert.False(harness.Cancellations.IsRegistered(operationId));
        Assert.Single(await harness.Invocations.ListAsync(operationId));
    }

    [Fact]
    public async Task Profile_switch_after_dispatch_preserves_recovery_required_without_redispatch()
    {
        var harness = await LlmChatOperationHarness.CreateAsync(
            profileChangeAfterDispatch: true);
        var operationId = LlmChatOperationId.New();
        await harness.Service.SendAsync(harness.CreateSendCommand(operationId, "hello"));

        await harness.DispatchAsync(operationId).WaitAsync(TimeSpan.FromSeconds(5));
        var result = await harness.Service.GetAsync(operationId);

        Assert.True(result.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.RecoveryRequired, result.Value!.Operation.Status);
        Assert.Equal(1, harness.Engine.SendCount);
        Assert.True(harness.Engine.DispatchExited.Task.IsCompletedSuccessfully);
        Assert.False(harness.Cancellations.IsRegistered(operationId));
    }
}

public sealed class LlmChatOperationRecoveryTests
{
    [Fact]
    public async Task Reconcile_rejects_live_owner()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        harness.Operations.Seed(harness.CreateOperation(operationId, LlmChatOperationStatus.Running) with
        {
            TurnAdmittedAtUtc = harness.Now,
            ProviderDispatchStartedAtUtc = harness.Now,
            ExecutionOwnerId = LlmChatExecutionOwnerId.New(),
            ExecutionEpoch = 1,
            ClaimedAtUtc = harness.Now,
            HeartbeatAtUtc = harness.Now,
            LeaseExpiresAtUtc = harness.Now.AddMinutes(1),
            DispatchPhase = LlmChatDispatchPhase.ProviderDispatchStarted
        });
        harness.Engine.SeedActiveTurn(operationId);

        var reconciled = await harness.Service.ReconcileAsync(operationId);
        var abandoned = await harness.Service.AbandonActiveTurnAsync(
            new AbandonLlmChatActiveTurnCommand(harness.ConversationId, operationId));

        Assert.True(reconciled.IsFailure);
        Assert.Equal(LlmChatErrorCodes.ActiveTurnConflict, Assert.Single(reconciled.Errors).Code);
        Assert.True(abandoned.IsFailure);
        Assert.Equal(0, harness.Engine.AbandonCount);
    }

    [Fact]
    public async Task Reconcile_committed_transcript_settles_succeeded()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        var operation = harness.CreateOperation(operationId, LlmChatOperationStatus.Running) with
        {
            TurnAdmittedAtUtc = harness.Now,
            ProviderDispatchStartedAtUtc = harness.Now,
            ProviderDispatchReturnedAtUtc = harness.Now
        };
        harness.Operations.Seed(operation);
        harness.Engine.SeedAssistantEvidence(operationId, "recovered answer");

        var reconciled = await harness.Service.ReconcileAsync(operationId);

        Assert.True(reconciled.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Succeeded, reconciled.Value!.Operation.Status);
        Assert.Equal("recovered answer", reconciled.Value.AssistantMessage!.Content);
        Assert.Equal(0, harness.Engine.SendCount);
    }

    [Fact]
    public async Task Reconcile_ambiguous_dispatch_remains_recovery_required()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        harness.Operations.Seed(harness.CreateOperation(operationId, LlmChatOperationStatus.Running) with
        {
            TurnAdmittedAtUtc = harness.Now,
            ProviderDispatchStartedAtUtc = harness.Now
        });
        harness.Engine.SeedActiveTurn(operationId);

        var reconciled = await harness.Service.ReconcileAsync(operationId);
        var abandoned = await harness.Service.AbandonActiveTurnAsync(
            new AbandonLlmChatActiveTurnCommand(harness.ConversationId, operationId));

        Assert.True(reconciled.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.RecoveryRequired, reconciled.Value!.Operation.Status);
        Assert.True(abandoned.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Failed, abandoned.Value!.Operation.Status);
        Assert.Equal(1, harness.Engine.AbandonCount);
    }

    [Fact]
    public async Task Crash_before_dispatch_remains_reclaimable_without_guessing_or_abandoning_transcript_data()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        harness.Operations.Seed(harness.CreateOperation(operationId, LlmChatOperationStatus.Running));

        var reconciled = await harness.Service.ReconcileAsync(operationId);

        Assert.True(reconciled.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Running, reconciled.Value!.Operation.Status);
        Assert.Equal(0, harness.Engine.AbandonCount);
    }

    [Fact]
    public async Task Reconcile_known_failed_attempt_settles_failed()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        harness.Operations.Seed(harness.CreateOperation(operationId, LlmChatOperationStatus.RecoveryRequired) with
        {
            TurnAdmittedAtUtc = harness.Now,
            ProviderDispatchStartedAtUtc = harness.Now,
            FailureCode = LlmChatErrorCodes.OperationRecoveryRequired
        });
        harness.Engine.SeedActiveTurn(operationId);
        await harness.Invocations.AppendAsync(CreateInvocation(
            harness,
            operationId,
            LlmChatInvocationOutcome.Failed,
            LlmChatErrorCodes.ProviderUnavailable));

        var reconciled = await harness.Service.ReconcileAsync(operationId);

        Assert.True(reconciled.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Failed, reconciled.Value!.Operation.Status);
        Assert.Equal(LlmChatErrorCodes.ProviderUnavailable, reconciled.Value.Operation.FailureCode);
        Assert.Equal(1, harness.Engine.AbandonCount);
        Assert.Equal(0, harness.Engine.SendCount);
    }

    [Fact]
    public async Task Reconcile_known_cancelled_attempt_settles_cancelled()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        harness.Operations.Seed(harness.CreateOperation(operationId, LlmChatOperationStatus.RecoveryRequired) with
        {
            TurnAdmittedAtUtc = harness.Now,
            ProviderDispatchStartedAtUtc = harness.Now,
            FailureCode = LlmChatErrorCodes.OperationRecoveryRequired
        });
        harness.Engine.SeedActiveTurn(operationId);
        await harness.Invocations.AppendAsync(CreateInvocation(
            harness,
            operationId,
            LlmChatInvocationOutcome.Cancelled,
            LlmChatErrorCodes.Cancelled));

        var reconciled = await harness.Service.ReconcileAsync(operationId);

        Assert.True(reconciled.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.Cancelled, reconciled.Value!.Operation.Status);
        Assert.Equal(1, harness.Engine.AbandonCount);
        Assert.Equal(0, harness.Engine.SendCount);
    }

    [Fact]
    public async Task Failed_compensation_escalates_to_recovery_instead_of_terminal_failure()
    {
        var harness = await LlmChatOperationHarness.CreateAsync();
        var operationId = LlmChatOperationId.New();
        harness.Operations.Seed(harness.CreateOperation(operationId, LlmChatOperationStatus.Running) with
        {
            TurnAdmittedAtUtc = harness.Now,
            ProviderDispatchStartedAtUtc = harness.Now,
            ProviderDispatchReturnedAtUtc = harness.Now
        });
        harness.Engine.SeedActiveTurn(operationId);
        harness.Engine.FailCompensation = true;
        await harness.Invocations.AppendAsync(new LlmChatInvocationRecord(
            operationId,
            harness.Revision.ProviderProfileId,
            harness.Revision.ProviderKind,
            harness.Revision.ProviderName,
            harness.Revision.Model,
            harness.Revision.Settings.ThinkingEffort,
            AgentReasoningEffortLevel.Low,
            1,
            LlmUsage.Zero,
            LlmChatInvocationOutcome.Failed,
            LlmChatErrorCodes.ProviderUnavailable,
            harness.Now,
            harness.Now,
            operationId.ToString()));

        var reconciled = await harness.Service.ReconcileAsync(operationId);

        Assert.True(reconciled.IsSuccess);
        Assert.Equal(LlmChatOperationStatus.RecoveryRequired, reconciled.Value!.Operation.Status);
    }

    private static LlmChatInvocationRecord CreateInvocation(
        LlmChatOperationHarness harness,
        LlmChatOperationId operationId,
        LlmChatInvocationOutcome outcome,
        string failureCode)
        => new(
            operationId,
            harness.Revision.ProviderProfileId,
            harness.Revision.ProviderKind,
            harness.Revision.ProviderName,
            harness.Revision.Model,
            harness.Revision.Settings.ThinkingEffort,
            AgentReasoningEffortLevel.Low,
            1,
            LlmUsage.Zero,
            outcome,
            failureCode,
            harness.Now,
            harness.Now,
            operationId.ToString());
}

public sealed class LlmChatOperationReducerTests
{
    [Fact]
    public void A_live_refusal_can_close_only_the_same_initial_dispatch_without_provider_evidence() {
        var now = DateTimeOffset.UtcNow;
        var lease = new LlmChatExecutionLeaseIdentity(LlmChatOperationId.New(), LlmChatExecutionOwnerId.New(), 2);
        var operation = new LlmChatOperation(lease.OperationId, LlmChatConversationId.New(), LlmChatOperationKind.SendTurn,
            new(new string('a', 64)), 1, LlmChatOperationStatus.Running, now, 0) {
            ExecutionOwnerId = lease.OwnerId, ExecutionEpoch = lease.Epoch, ProviderDispatchStartedAtUtc = now
        };
        var evidence = new LlmChatOperationDurableEvidence(operation, true, false, null, null, string.Empty);
        Assert.Equal(LlmChatOperationDecisionKind.CompensateAndFail, LlmChatOperationReducer.Reduce(evidence, lease).Kind);
        Assert.Equal(LlmChatOperationDecisionKind.RequireRecovery, LlmChatOperationReducer.Reduce(evidence).Kind);
        Assert.Equal(LlmChatOperationDecisionKind.RequireRecovery, LlmChatOperationReducer.Reduce(evidence,
            new LlmChatExecutionLeaseIdentity(operation.Id, lease.OwnerId, 1)).Kind);
        Assert.Equal(LlmChatOperationDecisionKind.RequireRecovery, LlmChatOperationReducer.Reduce(evidence,
            new LlmChatExecutionLeaseIdentity(operation.Id, LlmChatExecutionOwnerId.New(), 2)).Kind);
        Assert.Equal(LlmChatOperationDecisionKind.RequireRecovery, LlmChatOperationReducer.Reduce(
            evidence with { LastInvocationOutcome = LlmChatInvocationOutcome.Succeeded }, lease).Kind);
        Assert.Equal(LlmChatOperationDecisionKind.RequireRecovery, LlmChatOperationReducer.Reduce(
            evidence with { Operation = operation with { ProviderDispatchReturnedAtUtc = now } }, lease).Kind);
    }

    [Fact]
    public void Successful_attempt_requires_live_result_to_commit_and_restart_requires_recovery()
    {
        var operation = new LlmChatOperation(
            LlmChatOperationId.New(),
            LlmChatConversationId.New(),
            LlmChatOperationKind.SendTurn,
            new LlmChatRequestFingerprint(new string('a', 64)),
            1,
            LlmChatOperationStatus.Running,
            DateTimeOffset.UtcNow,
            0);
        var durable = new LlmChatOperationDurableEvidence(
            operation,
            true,
            false,
            null,
            LlmChatInvocationOutcome.Succeeded,
            string.Empty);

        var restart = LlmChatOperationReducer.Reduce(durable);
        var live = LlmChatOperationReducer.Reduce(durable with { HasPendingAssistantResult = true });

        Assert.Equal(LlmChatOperationDecisionKind.RequireRecovery, restart.Kind);
        Assert.Equal(LlmChatOperationDecisionKind.CommitSucceeded, live.Kind);
    }
}

public sealed class LlmChatOperationTransitionRegressionTests
{
    [Fact]
    public void Committed_cancellation_cannot_transition_to_succeeded()
    {
        var now = DateTimeOffset.UtcNow;
        var operation = new LlmChatOperation(
            LlmChatOperationId.New(),
            LlmChatConversationId.New(),
            LlmChatOperationKind.SendTurn,
            new LlmChatRequestFingerprint(new string('d', 64)),
            1,
            LlmChatOperationStatus.CancellationRequested,
            now,
            0)
        {
            CancellationRequestedAtUtc = now
        };

        var transitions = typeof(LlmChatOperation).Assembly.GetType(
            "CanDoItAll.AgentFramework.Llm.SimpleChats.Operations.LlmChatOperationTransitions",
            throwOnError: true)!;
        var completeTranscript = transitions.GetMethod(
            "CompleteTranscript",
            BindingFlags.Public | BindingFlags.Static)!;

        var exception = Assert.Throws<TargetInvocationException>(() => completeTranscript.Invoke(
            null,
            [operation, now.AddSeconds(1), 3L, Guid.NewGuid()]));

        Assert.IsType<InvalidOperationException>(exception.InnerException);
    }
}

public sealed class LlmChatInvocationAuditTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Lost_policy_after_dispatch_reservation_stops_transport_without_manufacturing_history(bool stream) {
        var now = new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero);
        var clock = new FixedTimeProvider(now);
        var id = LlmChatOperationId.New();
        var operations = new InMemoryLlmChatOperationRepository();
        operations.Seed(new(id, LlmChatConversationId.New(), LlmChatOperationKind.SendTurn,
            new(new string('a', 64)), 1, LlmChatOperationStatus.Running, now, 0) { TurnAdmittedAtUtc = now });
        var records = new InMemoryLlmChatInvocationRecordRepository();
        var scope = new LlmChatOperationScopeAccessor();
        var work = new InlineLlmChatUnitOfWork();
        var sink = new LlmChatOperationEvidenceService(operations, records, work, scope, clock,
            LlmChatOperationEventTestFactory.Create(operations, work, scope, clock));
        var provider = ProviderRuntimeTestData.CreateProvider();
        var checks = 0;
        var request = new LlmInvocationRequest(provider, "model-fast", [new LlmMessage(LlmMessageRole.User, "input")],
            correlationId: id.ToString()) {
            RevalidateAsync = async token => {
                var started = (await operations.TryGetAsync(id, token))!.ProviderDispatchStartedAtUtc;
                checks++;
                if (started.HasValue) {
                    throw new LlmChatConversationEngineException(LlmChatErrorCodes.AuthorizationChanged, "Authority revoked.");
                }
            }
        };
        var sends = 0;
        var identity = ProviderRuntimeTestData.RuntimeIdentity;
        var refusals = 0;
        using var operation = scope.Push(new(id, new(identity.ActiveProfileId!.Value, identity.ActiveFingerprint!, identity.Generation)) {
            FirstDispatchRefused = () => refusals++
        });
        var resolver = new ProviderModelCapabilityResolver();
        if (stream) {
            var port = new AuditedLlmChatStreamingInvocationPort(new DelegatingStreamingInvocationPort(StreamAsync), sink,
                resolver, scope, clock, new LlmChatStreamingConsumerState());
            await Assert.ThrowsAsync<LlmChatConversationEngineException>(async () => {
                await foreach (var _ in port.StreamAsync(request)) {
                }
            });
        } else {
            var port = new AuditedLlmChatInvocationPort(new DelegatingInvocationPort(SendAsync), sink, resolver, scope, clock);
            await Assert.ThrowsAsync<LlmChatConversationEngineException>(() => port.InvokeAsync(request));
        }
        Assert.Equal(2, checks);
        Assert.Equal(1, refusals);
        Assert.Equal(0, sends);
        Assert.Equal(0, request.History.Attempts.Count);
        Assert.Empty(await records.ListAsync(id));

        async Task<LlmInvocationResult> SendAsync(LlmInvocationRequest input, CancellationToken token) {
            await input.RevalidateAsync!(token);
            sends++;
            return new("answer", input.Model, LlmUsage.Zero);
        }

        async IAsyncEnumerable<LlmStreamingUpdate> StreamAsync(LlmInvocationRequest input,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token) {
            yield return new LlmStreamingAttemptStarted(1, provider.Id, provider.Kind, input.Model,
                LlmStreamingDeliveryMode.Incremental, now);
            await SendAsync(input, token);
        }
    }

    [Fact]
    public async Task Audited_buffered_call_declares_owner_and_preserves_exact_attempt_evidence() {
        HistoryInvocationContext? seen = null;
        var attemptId = ProviderAttemptId.New();
        var harness = LlmChatInvocationAuditHarness.Create(null, request => {
            seen = request.History;
            var now = DateTimeOffset.UtcNow;
            var start = new HistoryAttemptStart(HistoryEntryId.New(),
                new(Guid.NewGuid(), Guid.NewGuid(), "fixture"), new(0, 0),
                request.History.RequestId, attemptId, now,
                new(new(request.Provider.Id), request.Provider.Name, request.Provider.Kind.ToString(),
                    new(request.Model), new(request.Model)), HistoryOperation.CompleteChat,
                request.History.Workload, request.History.Caller, new(new(), 0));
            request.History.Attempts.Add(start);
            request.History.Attempts.Complete(start, new(HistoryOutcome.Succeeded, now.AddSeconds(1),
                new(HistoryUsageState.Complete, 7, 3), new(HistoryPriceState.Unpriced)));
            return new LlmInvocationResult("answer", request.Model, new LlmUsage(700, 300, 0));
        });
        var caller = new HistoryCaller(HistoryAuthenticationKind.ManagedCredential, new(Guid.NewGuid()), "issuer", "client");
        await harness.InvokeAsync(caller);
        Assert.NotNull(seen);
        Assert.Equal(caller, seen.Caller);
        Assert.Equal(HistoryWorkload.SimpleChat, seen.Workload);
        Assert.Equal(harness.OperationId.Value.ToString("N"), seen.Owner!.OwnerId.Value);
        Assert.Null(seen.CurrentTurn);
        var invocation = Assert.Single(await harness.Invocations.ListAsync(harness.OperationId));
        var attempt = Assert.Single(invocation.HistoryAttempts);
        Assert.Equal(attemptId, attempt.AttemptId);
        Assert.Equal(caller, attempt.Caller);
        Assert.Equal(7, attempt.Usage.InputTokens);
        Assert.Equal(700, invocation.Usage.InputTokens);
    }


    [Fact]
    public async Task Streaming_audit_records_each_actual_attempt_with_its_own_usage_and_ordinal()
    {
        var now = new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero);
        var provider = ProviderRuntimeTestData.CreateProvider();
        var operationId = LlmChatOperationId.New();
        var operations = new InMemoryLlmChatOperationRepository();
        operations.Seed(new LlmChatOperation(
            operationId,
            LlmChatConversationId.New(),
            LlmChatOperationKind.SendTurn,
            new LlmChatRequestFingerprint(new string('b', 64)),
            1,
            LlmChatOperationStatus.Running,
            now,
            0)
        {
            TurnAdmittedAtUtc = now
        });
        var invocations = new InMemoryLlmChatInvocationRecordRepository();
        var scope = new LlmChatOperationScopeAccessor();
        var unitOfWork = new InlineLlmChatUnitOfWork();
        var timeProvider = new FixedTimeProvider(now.AddSeconds(3));
        var evidence = new LlmChatOperationEvidenceService(
            operations,
            invocations,
            unitOfWork,
            scope,
            timeProvider,
            LlmChatOperationEventTestFactory.Create(operations, unitOfWork, scope, timeProvider));
        var failedUsage = new LlmUsage(2, 1);
        var successfulUsage = new LlmUsage(3, 2, 1);
        var inner = new SequenceStreamingInvocationPort(
        [
            new LlmStreamingAttemptStarted(
                1,
                provider.Id,
                provider.Kind,
                "model-fast",
                LlmStreamingDeliveryMode.Incremental,
                now),
            new LlmStreamingFailed(
                1,
                LlmInvocationFailureKind.ProviderFailure,
                failedUsage,
                true,
                now.AddSeconds(1)) { AttemptUsage = failedUsage },
            new LlmStreamingAttemptStarted(
                2,
                provider.Id,
                provider.Kind,
                "model-fast",
                LlmStreamingDeliveryMode.Incremental,
                now.AddSeconds(1)),
            new LlmStreamingTextDelta(2, "answer", 1),
            new LlmStreamingCompleted(
                2,
                "model-fast",
                "stop",
                failedUsage.Add(successfulUsage),
                LlmStreamingDeliveryMode.Incremental,
                now.AddSeconds(2)) { AttemptUsage = successfulUsage }
        ]);
        var port = new AuditedLlmChatStreamingInvocationPort(
            inner,
            evidence,
            new ProviderModelCapabilityResolver(),
            scope,
            new FixedTimeProvider(now.AddSeconds(3)),
            new LlmChatStreamingConsumerState());
        var request = new LlmInvocationRequest(
            provider,
            "model-fast",
            [new LlmMessage(LlmMessageRole.User, "hello")],
            correlationId: operationId.ToString());
        using var operation = scope.Push(new LlmChatOperationExecutionContext(
            operationId,
            new LlmChatRuntimeIdentity(
                ProviderRuntimeTestData.RuntimeIdentity.ActiveProfileId!.Value,
                ProviderRuntimeTestData.RuntimeIdentity.ActiveFingerprint!,
                ProviderRuntimeTestData.RuntimeIdentity.Generation)));

        await foreach (var _ in port.StreamAsync(request))
        {
        }

        var records = await invocations.ListAsync(operationId);
        Assert.Collection(
            records,
            record =>
            {
                Assert.Equal(1, record.Ordinal);
                Assert.Equal(LlmChatInvocationOutcome.Failed, record.Outcome);
                Assert.Equal(failedUsage, record.Usage);
            },
            record =>
            {
                Assert.Equal(2, record.Ordinal);
                Assert.Equal(LlmChatInvocationOutcome.Succeeded, record.Outcome);
                Assert.Equal(successfulUsage, record.Usage);
            });
    }

    [Fact]
    public async Task Failed_provider_usage_is_retained_outside_the_transcript()
    {
        var context = LlmChatInvocationAuditHarness.Create(
            requestedEffort: null,
            invoke: request => throw new LlmInvocationException(
                LlmInvocationFailureKind.ProviderFailure,
                request.Provider.Name,
                request.Model,
                request.CorrelationId,
                usage: new LlmUsage(7, 3, 2)));

        await Assert.ThrowsAsync<LlmInvocationException>(() => context.InvokeAsync());

        var record = Assert.Single(await context.Invocations.ListAsync(context.OperationId));
        Assert.Equal(LlmChatInvocationOutcome.Failed, record.Outcome);
        Assert.Equal(new LlmUsage(7, 3, 2), record.Usage);
        Assert.Equal(LlmChatInvocationUsageEvidenceStatus.Observed, record.UsageStatus);
        Assert.Equal(LlmChatInvocationPricingEvidenceStatus.CalculatedAtExecution, record.PricingStatus);
        Assert.True(record.CalculatedCostUsd > 0m);
        Assert.Equal(ProviderPricingSnapshot.ProfileHashLength, record.PricingProfileHash.Length);
        Assert.Equal(ProviderPricingSnapshot.Version, record.PricingVersion);
    }

    [Theory]
    [InlineData(null, AgentReasoningEffortLevel.Low)]
    [InlineData(AgentReasoningEffortLevel.None, AgentReasoningEffortLevel.None)]
    public async Task Audit_distinguishes_provider_default_from_explicit_none(
        AgentReasoningEffortLevel? requested,
        AgentReasoningEffortLevel expectedEffective)
    {
        var context = LlmChatInvocationAuditHarness.Create(
            requested,
            request => new LlmInvocationResult(request.Model, "answer", new LlmUsage(2, 1)));

        await context.InvokeAsync();

        var record = Assert.Single(await context.Invocations.ListAsync(context.OperationId));
        Assert.Equal(requested, record.RequestedThinkingEffort);
        Assert.Equal(expectedEffective, record.EffectiveThinkingEffort);
    }

    [Fact]
    public async Task Deadline_is_a_failed_attempt_for_both_direct_and_recovery_reduction()
    {
        var context = LlmChatInvocationAuditHarness.Create(
            requestedEffort: null,
            invoke: request => throw new LlmInvocationException(
                LlmInvocationFailureKind.DeadlineExceeded,
                request.Provider.Name,
                request.Model,
                request.CorrelationId));

        await Assert.ThrowsAsync<LlmInvocationException>(() => context.InvokeAsync());

        var record = Assert.Single(await context.Invocations.ListAsync(context.OperationId));
        Assert.Equal(LlmChatInvocationOutcome.Failed, record.Outcome);
        Assert.Equal(LlmChatErrorCodes.DeadlineExceeded, record.FailureCode);
        Assert.Equal(
            LlmChatInvocationUsageEvidenceStatus.MissingAfterProviderActivity,
            record.UsageStatus);
        Assert.Equal(LlmChatInvocationPricingEvidenceStatus.Unpriced, record.PricingStatus);
        Assert.Null(record.CalculatedCostUsd);
    }

    [Fact]
    public async Task ProviderDispatchedWithoutUsageIsExplicitlyUnknown()
    {
        var context = LlmChatInvocationAuditHarness.Create(
            requestedEffort: null,
            invoke: request => new LlmInvocationResult(request.Model, "answer", LlmUsage.Zero));

        await context.InvokeAsync();

        var record = Assert.Single(await context.Invocations.ListAsync(context.OperationId));
        Assert.Equal(LlmChatInvocationUsageEvidenceStatus.UsageUnavailable, record.UsageStatus);
        Assert.Equal(LlmChatInvocationPricingEvidenceStatus.Unpriced, record.PricingStatus);
        Assert.Null(record.CalculatedCostUsd);
    }
}
