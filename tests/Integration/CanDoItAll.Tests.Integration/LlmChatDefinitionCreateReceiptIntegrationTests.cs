using System.Data.Common;
using System.Reflection;
using System.Text.Json;
using CanDoItAll.Agents.SimpleChats;
using CanDoItAll.AgentFramework.Persistence;
using CanDoItAll.Tests.Integration.Runtime;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Entities;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Runtime;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Tooling;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PersistedProviderProfile = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderProfile;

namespace CanDoItAll.Tests.Integration.LlmChats;

public sealed partial class LlmChatDefinitionCreateReceiptIntegrationTests {
    [Fact]
    public async Task Replay_survives_persisted_provider_disablement_through_the_canonical_resolver() {
        await using var database = ReceiptDatabase.Create("simple-chat-create-provider-change");
        await using var application = await database.OpenAsync(null);
        var admission = CreateCommand();
        admission = admission with { Definition = admission.Definition with {
            Model = "gpt-5", Settings = admission.Definition.Settings with { ThinkingEffort = null }
        } };
        var completeFactory = application.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using (var seed = await completeFactory.CreateDbContextAsync()) {
            seed.Add(new PersistedProviderProfile {
                Id = admission.Definition.ProviderProfileId, Name = "Receipt provider",
                ConnectorPluginKey = CanDoItAll.Modules.AgentFramework.ProviderManagement.OpenAiProviderAdministrationConnector.PluginKey,
                BaseUrl = "https://provider.example.invalid", DefaultModel = admission.Definition.Model,
                IsEnabled = true, SupportsStructuredOutput = true
            });
            await seed.SaveChangesAsync();
        }

        await RefreshProvidersAsync(application);
        LlmChatDefinitionCreateReceipt original;
        await using (var createScope = application.Services.CreateAsyncScope()) {
            var created = await createScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>()
                .CreateOnceAsync(admission);
            Assert.True(created.IsSuccess);
            original = created.Value!.Receipt;
        }

        await using (var configuration = await completeFactory.CreateDbContextAsync()) {
            Assert.Equal(1, await configuration.Set<PersistedProviderProfile>()
                .Where(row => row.Id == admission.Definition.ProviderProfileId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.IsEnabled, false)));
        }

        await RefreshProvidersAsync(application);
        await using var replayScope = application.Services.CreateAsyncScope();
        var current = await replayScope.ServiceProvider.GetRequiredService<CanonicalLlmChatProviderResolver>()
            .ResolveAsync(admission.Definition.ProviderProfileId, admission.Definition.Model, null);
        Assert.Equal(LlmChatErrorCodes.ProviderUnavailable, Assert.Single(current.Errors).Code);
        var replay = await replayScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>()
            .CreateOnceAsync(admission);
        Assert.True(replay.IsSuccess);
        Assert.True(replay.Value!.WasReplay);
        Assert.Equal(original, replay.Value.Receipt);
        await AssertCountsAsync(application, 1, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Independent_instances_competing_for_one_intent_commit_one_effect(bool changedPayload) {
        await using var database = ReceiptDatabase.Create("simple-chat-create-race");
        var admission = CreateCommand();
        var firstResolver = new Resolver { Pause = true };
        var secondResolver = new Resolver { Reject = true };
        var secondCommands = new ClaimCommands();
        await using var first = await database.OpenAsync(firstResolver);
        await using var second = await database.OpenAsync(secondResolver, secondCommands);
        Assert.NotSame(first.Services.GetRequiredService<CoordinatedDatabaseTransaction>(),
            second.Services.GetRequiredService<CoordinatedDatabaseTransaction>());
        await using var firstScope = first.Services.CreateAsyncScope();
        await using var secondScope = second.Services.CreateAsyncScope();
        var firstTask = firstScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>()
            .CreateOnceAsync(admission);
        Task<Result<LlmChatDefinitionCreateResponse>>? secondTask = null;
        try {
            await firstResolver.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var secondCommand = changedPayload
                ? admission with { Definition = admission.Definition with { SystemPrompt = "Competing payload" } }
                : admission;
            secondTask = secondScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>()
                .CreateOnceAsync(secondCommand);
            await secondCommands.Attempted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(firstTask.IsCompleted);
            Assert.False(secondTask.IsCompleted);
        } finally {
            firstResolver.Release.TrySetResult();
        }

        var created = await firstTask.WaitAsync(TimeSpan.FromSeconds(10));
        var competed = await secondTask!.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(created.IsSuccess);
        Assert.False(created.Value!.WasReplay);
        if (changedPayload) {
            Assert.Equal(LlmChatErrorCodes.DefinitionCreateIntentConflict, Assert.Single(competed.Errors).Code);
        } else {
            Assert.True(competed.IsSuccess);
            Assert.True(competed.Value!.WasReplay);
            Assert.Equal(created.Value.Receipt, competed.Value.Receipt);
        }

        Assert.Equal(1, firstResolver.Calls);
        Assert.Equal(0, secondResolver.Calls);
        await AssertCountsAsync(first, 1, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Lost_acknowledgement_replays_after_restart_without_resolving_current_provider(bool argumentFailure) {
        await using var database = ReceiptDatabase.Create("simple-chat-create-lost-ack");
        var admission = CreateCommand();
        Exception failure = argumentFailure
            ? new ArgumentException("The acknowledgement failed after commit.")
            : new AcknowledgementLostException();
        LlmChatDefinitionCreateReceipt original;
        await using (var before = await database.OpenAsync(new Resolver(), acknowledgementFailure: failure)) {
            await using var scope = before.Services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>();
            var thrown = await Record.ExceptionAsync(() => service.CreateOnceAsync(admission));
            var committed = Assert.IsType<LlmChatCommittedException<Result<LlmChatDefinitionCreateResponse>>>(thrown);
            Assert.Same(failure, committed.InnerException);
            original = (await service.FindReceiptAsync(admission.Key)).Value!;
            Assert.NotNull(original);
            await AssertCountsAsync(before, 1, 1);
        }

        var unavailable = new Resolver { Reject = true };
        await using var restarted = await database.OpenAsync(unavailable);
        await using var restartedScope = restarted.Services.CreateAsyncScope();
        var receipts = restartedScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>();
        var recovered = await receipts.FindReceiptAsync(admission.Key);
        var replay = await receipts.CreateOnceAsync(admission);
        Assert.Equal(original, recovered.Value);
        Assert.True(replay.IsSuccess);
        Assert.True(replay.Value!.WasReplay);
        Assert.Equal(original, replay.Value.Receipt);
        Assert.Equal(0, unavailable.Calls);
        await AssertCountsAsync(restarted, 1, 1);
    }

    [Fact]
    public async Task Replay_preserves_human_revision_and_archive_when_provider_configuration_changes() {
        await using var database = ReceiptDatabase.Create("simple-chat-create-human-edit");
        var resolver = new Resolver();
        await using var application = await database.OpenAsync(resolver);
        var admission = CreateCommand();
        LlmChatDefinitionCreateReceipt original;
        await using (var createScope = application.Services.CreateAsyncScope()) {
            original = (await createScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>()
                .CreateOnceAsync(admission)).Value!.Receipt;
        }

        await using (var humanScope = application.Services.CreateAsyncScope()) {
            var definitions = humanScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionApplicationService>();
            var command = admission.Definition;
            var edited = await definitions.UpdateAsync(new(original.DefinitionId, "Human name", command.Summary,
                command.AvatarImageUrl, "Human prompt", command.ProviderProfileId, command.Model, command.Settings,
                command.Timeout, command.ResponseFormat, "Human revision", 0, ["human"]));
            Assert.True(edited.IsSuccess);
            var archived = await definitions.ChangeStatusAsync(new(original.DefinitionId, LlmChatDefinitionStatus.Archived, 1));
            Assert.True(archived.IsSuccess);
        }

        resolver.Reject = true;
        var callsBeforeReplay = resolver.Calls;
        await using var replayScope = application.Services.CreateAsyncScope();
        var replay = await replayScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>()
            .CreateOnceAsync(admission);
        var current = (await replayScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionApplicationService>()
            .GetAsync(original.DefinitionId)).Value!;
        Assert.Equal(original, replay.Value!.Receipt);
        Assert.True(replay.Value.WasReplay);
        Assert.Equal(1, replay.Value.Receipt.DefinitionRevision.Value);
        Assert.Equal(0, replay.Value.Receipt.OriginalConcurrencyToken);
        Assert.Equal(LlmChatDefinitionStatus.Archived, current.Definition.Status);
        Assert.Equal(2, current.Definition.CurrentRevision.Value);
        Assert.Equal(2, current.Definition.ConcurrencyToken);
        Assert.Equal("Human name", current.Definition.Name);
        Assert.Equal("Human prompt", current.Revision.SystemPrompt);
        Assert.Equal(["human"], current.NormalizedTags);
        Assert.Equal(callsBeforeReplay, resolver.Calls);
        await AssertCountsAsync(application, 1, 1, revisions: 2);
    }

    [Fact]
    public async Task Every_create_field_participates_in_the_semantic_conflict_check() {
        await using var database = ReceiptDatabase.Create("simple-chat-create-payload");
        var resolver = new Resolver();
        await using var application = await database.OpenAsync(resolver);
        await using var scope = application.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>();
        var admission = CreateCommand();
        var original = (await service.CreateOnceAsync(admission)).Value!.Receipt;
        var command = admission.Definition;
        CreateLlmChatDefinitionCommand[] changed = [
            command with { Name = "Other" },
            command with { Summary = "Other summary" },
            command with { AvatarImageUrl = "https://example.invalid/other.png" },
            command with { SystemPrompt = "Other prompt" },
            command with { ProviderProfileId = Guid.NewGuid() },
            command with { Model = "other-model" },
            command with { Settings = command.Settings with { Temperature = 0.7 } },
            command with { Settings = command.Settings with { ThinkingEffort = AgentReasoningEffortLevel.High } },
            command with { Settings = command.Settings with { ModelParameterConfigurationJson = "{\"a\":2}" } },
            command with { Timeout = command.Timeout!.Value + TimeSpan.FromTicks(1) },
            command with { ResponseFormat = null },
            command with { ResponseFormat = command.ResponseFormat! with { RequireJson = false } },
            command with { ResponseFormat = command.ResponseFormat! with { SchemaJson = "{\"type\":\"array\"}" } },
            command with { ResponseFormat = command.ResponseFormat! with { SchemaName = "other-schema" } },
            command with { ResponseFormat = command.ResponseFormat! with { SchemaDescription = "Other description" } },
            command with { RevisionReason = "Other reason" },
            command with { Tags = ["other"] }
        ];
        resolver.Reject = true;
        foreach (var payload in changed) {
            var result = await service.CreateOnceAsync(admission with { Definition = payload });
            Assert.Equal(LlmChatErrorCodes.DefinitionCreateIntentConflict, Assert.Single(result.Errors).Code);
        }

        Assert.Equal(original, (await service.FindReceiptAsync(admission.Key)).Value);
        Assert.Equal(1, resolver.Calls);
        await AssertCountsAsync(application, 1, 1);
    }

    [Fact]
    public async Task Canonical_field_normalization_and_json_property_order_replay_the_original_receipt() {
        await using var database = ReceiptDatabase.Create("simple-chat-create-canonical");
        var resolver = new Resolver();
        await using var application = await database.OpenAsync(resolver);
        await using var scope = application.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>();
        var request = CreateCommand();
        var admission = request with { Definition = request.Definition with { Tags = ["alpha", "beta", "shared", "api"] } };
        var original = (await service.CreateOnceAsync(admission)).Value!.Receipt;
        var command = admission.Definition;
        var prepared = LlmChatDefinitionCreatePreparation.Prepare(command);
        Assert.Equal(["alpha", "api", "beta", "shared"], prepared.Definition.Tags);
        var ownerReceipts = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptRepository>();
        Assert.Equal(prepared.Fingerprint, (await ownerReceipts.TryGetReceiptAsync(admission.Key))!.Fingerprint);
        var definitions = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionApplicationService>();
        var current = (await definitions.GetAsync(original.DefinitionId)).Value!;
        Assert.Equal(["alpha", "beta"], current.NormalizedTags);
        Assert.Equal(["api", "alpha", "beta"], current.EffectiveTags);
        var reordered = command with {
            Name = "  " + command.Name + "  ",
            Summary = command.Summary + "  ",
            AvatarImageUrl = command.AvatarImageUrl + "  ",
            Model = " " + command.Model,
            RevisionReason = " " + command.RevisionReason,
            Tags = [" BETA ", " SHARED ", "Api", "ALPHA"],
            Settings = command.Settings with { ModelParameterConfigurationJson = "{\"b\":{\"y\":2,\"x\":1},\"a\":1}" },
            ResponseFormat = command.ResponseFormat! with {
                SchemaName = " " + command.ResponseFormat.SchemaName,
                SchemaDescription = command.ResponseFormat.SchemaDescription + " ",
                SchemaJson = "{\"properties\":{\"answer\":{\"type\":\"string\"}},\"type\":\"object\"}"
            }
        };
        var replay = await service.CreateOnceAsync(admission with { Definition = reordered });
        Assert.True(replay.IsSuccess);
        Assert.True(replay.Value!.WasReplay);
        Assert.Equal(original, replay.Value.Receipt);
        var withoutRequestedSharingTags = await service.CreateOnceAsync(request);
        Assert.Equal(LlmChatErrorCodes.DefinitionCreateIntentConflict, Assert.Single(withoutRequestedSharingTags.Errors).Code);
        var duplicate = await service.CreateOnceAsync(new(NewKey(), command with { Tags = ["alpha", " ALPHA "] }));
        Assert.Equal(LlmChatErrorCodes.InvalidRequest, Assert.Single(duplicate.Errors).Code);
        Assert.Equal(1, resolver.Calls);
        await AssertCountsAsync(application, 1, 1);
    }

    [Fact]
    public async Task Intent_is_scoped_by_producer_actor_and_history_namespace_without_name_deduplication() {
        await using var database = ReceiptDatabase.Create("simple-chat-create-scope");
        await using var application = await database.OpenAsync(new Resolver());
        await using var scope = application.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>();
        var admission = CreateCommand();
        LlmChatDefinitionCreateScope[] scopes = [admission.Key.Scope,
            new("other-producer", "operator", "history"),
            new("producer", "other-actor", "history"),
            new("producer", "operator", "other-history")];
        var ids = new HashSet<LlmChatDefinitionId>();
        foreach (var item in scopes) {
            var result = await service.CreateOnceAsync(admission with { Key = new(item, admission.Key.IntentId) });
            Assert.True(result.IsSuccess);
            Assert.False(result.Value!.WasReplay);
            Assert.True(ids.Add(result.Value.Receipt.DefinitionId));
        }

        Assert.Null((await service.FindReceiptAsync(NewKey())).Value);
        await AssertCountsAsync(application, 4, 4);
        await using var otherDatabase = ReceiptDatabase.Create("simple-chat-create-other-profile");
        await using var otherApplication = await otherDatabase.OpenAsync(new Resolver());
        await using var otherScope = otherApplication.Services.CreateAsyncScope();
        Assert.Null((await otherScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>()
            .FindReceiptAsync(admission.Key)).Value);
        await AssertCountsAsync(otherApplication, 0, 0);
    }

    [Fact]
    public async Task Deferred_constraint_prevents_orphan_receipts_and_preserves_the_original_revision() {
        await using var database = ReceiptDatabase.Create("simple-chat-create-receipt-fk");
        await using var application = await database.OpenAsync(new Resolver());
        await using var scope = application.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>();
        var admission = CreateCommand();
        var original = (await service.CreateOnceAsync(admission)).Value!.Receipt;
        var owner = scope.ServiceProvider.GetRequiredService<SimpleChatsDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptRepository>();
        var orphanKey = NewKey();
        await using (var transaction = await owner.Database.BeginTransactionAsync()) {
            var orphan = new LlmChatDefinitionCreateClaim(new(orphanKey, LlmChatDefinitionId.New(), new(1), 0,
                DateTimeOffset.UtcNow), new(new string('a', 64)));
            Assert.True(await repository.TryClaimAsync(orphan));
            var failure = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync());
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, failure.SqlState);
            Assert.Equal("FK_LlmChats_CreateReceipt_OriginalRevision", failure.ConstraintName);
        }

        Assert.Null((await service.FindReceiptAsync(orphanKey)).Value);
        var deletion = await Assert.ThrowsAsync<PostgresException>(() => owner.Set<LlmChatDefinitionRevisionRow>()
            .Where(row => row.DefinitionId == original.DefinitionId.Value && row.Revision == 1).ExecuteDeleteAsync());
        Assert.Equal(PostgresErrorCodes.RestrictViolation, deletion.SqlState);
        Assert.Equal("FK_LlmChats_CreateReceipt_OriginalRevision", deletion.ConstraintName);
        Assert.Equal(original, (await service.FindReceiptAsync(admission.Key)).Value);
        await AssertCountsAsync(application, 1, 1);
    }

    [Fact]
    public async Task Fault_after_effect_flush_rolls_back_the_effect_and_raw_receipt_in_the_same_transaction() {
        await using var database = ReceiptDatabase.Create("simple-chat-create-rollback");
        var commands = new ClaimCommands();
        var failure = new FlushFailure(commands, afterFlush: true);
        await using var application = await database.OpenAsync(new Resolver(), commands, failure);
        await using var scope = application.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>();
        var admission = CreateCommand();
        var thrown = await Assert.ThrowsAsync<InjectedCreateFailure>(() => service.CreateOnceAsync(admission));
        Assert.Same(failure.Failure, thrown);
        Assert.True(failure.SawDefinition);
        Assert.True(failure.SawSameTransaction);
        Assert.Null((await service.FindReceiptAsync(admission.Key)).Value);
        await AssertCountsAsync(application, 0, 0);
        var retried = await service.CreateOnceAsync(admission);
        Assert.True(retried.IsSuccess);
        Assert.False(retried.Value!.WasReplay);
        await AssertCountsAsync(application, 1, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_attempt_cleanup_preserves_unrelated_tracking_and_cannot_flush_an_abandoned_definition(bool afterFlush) {
        await using var database = ReceiptDatabase.Create("simple-chat-create-cleanup");
        var commands = new ClaimCommands();
        var failure = new FlushFailure(commands, afterFlush) { Armed = false };
        await using var application = await database.OpenAsync(new Resolver(), commands, failure);
        await using var scope = application.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        using var execution = PushExecution(services);
        var definitions = services.GetRequiredService<ILlmChatDefinitionApplicationService>();
        var receipts = services.GetRequiredService<LlmChatDefinitionApplicationService>();
        var command = CreateCommand();
        var unrelated = (await definitions.CreateAsync(command.Definition with { Name = "Unrelated" })).Value!;
        var owner = services.GetRequiredService<SimpleChatsDbContext>();
        var tracked = await owner.Set<LlmChatDefinitionRow>().SingleAsync(row => row.Id == unrelated.Definition.Id.Value);
        tracked.Name = "Unrelated pending edit";
        failure.Armed = true;
        var thrown = await Assert.ThrowsAsync<InjectedCreateFailure>(() => receipts.CreateOnceAsync(command));
        Assert.Same(failure.Failure, thrown);
        Assert.Equal(EntityState.Modified, owner.Entry(tracked).State);
        Assert.DoesNotContain(owner.ChangeTracker.Entries<LlmChatDefinitionRow>(), entry => entry.Entity.Id == failure.AttemptedId);
        Assert.DoesNotContain(owner.ChangeTracker.Entries<LlmChatDefinitionRevisionRow>(), entry => entry.Entity.DefinitionId == failure.AttemptedId);
        Assert.DoesNotContain(owner.ChangeTracker.Entries<LlmChatDefinitionTagRow>(), entry => entry.Entity.DefinitionId == failure.AttemptedId);
        var ordinary = await definitions.CreateAsync(command.Definition with { Name = "After rejection" });
        Assert.True(ordinary.IsSuccess);
        Assert.Equal(EntityState.Modified, owner.Entry(tracked).State);
        await using var observer = await application.Services.GetRequiredService<IDbContextFactory<SimpleChatsDbContext>>().CreateDbContextAsync();
        Assert.Equal("Unrelated", (await observer.Set<LlmChatDefinitionRow>().AsNoTracking().SingleAsync(row => row.Id == tracked.Id)).Name);
        await owner.SaveChangesAsync();
        Assert.Null((await receipts.FindReceiptAsync(command.Key)).Value);
        await AssertCountsAsync(application, 2, 0);
        Assert.False(await observer.Set<LlmChatDefinitionRow>().AnyAsync(row => row.Id == failure.AttemptedId));
        Assert.Equal("Unrelated pending edit", (await observer.Set<LlmChatDefinitionRow>().SingleAsync(row => row.Id == tracked.Id)).Name);
    }

    [Fact]
    public async Task Rejected_nested_create_cannot_commit_its_reservation_when_the_failure_result_is_swallowed() {
        await using var database = ReceiptDatabase.Create("simple-chat-create-nested-rejection");
        var resolver = new Resolver { Reject = true };
        await using var application = await database.OpenAsync(resolver);
        await using var scope = application.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        using var execution = PushExecution(services);
        var unitOfWork = services.GetRequiredService<ILlmChatUnitOfWork>();
        var writer = services.GetRequiredService<LlmChatDefinitionApplicationService>();
        var callback = false;
        var admission = CreateCommand();
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => unitOfWork.ExecuteAsync(async token => {
            var rejected = await writer.CreateOnceAsync(admission, token);
            Assert.Equal(LlmChatErrorCodes.ProviderNotFound, Assert.Single(rejected.Errors).Code);
            unitOfWork.RegisterPostCommit(() => callback = true);
            return true;
        }));
        Assert.Contains("nested work failed", thrown.Message, StringComparison.Ordinal);
        Assert.NotNull(thrown.InnerException);
        Assert.Contains("reserving its intent", thrown.InnerException.Message, StringComparison.Ordinal);
        Assert.False(callback);
        Assert.Null((await writer.FindReceiptAsync(admission.Key)).Value);
        await AssertCountsAsync(application, 0, 0);
        resolver.Reject = false;
        var retried = await writer.CreateOnceAsync(admission);
        Assert.True(retried.IsSuccess);
        Assert.False(retried.Value!.WasReplay);
        await AssertCountsAsync(application, 1, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nested_exception_preserves_original_cause_and_rolls_back_flushed_work(bool swallow) {
        await using var database = ReceiptDatabase.Create("simple-chat-create-nested-fault");
        await using var application = await database.OpenAsync(new Resolver());
        await using var scope = application.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        using var execution = PushExecution(services);
        var unitOfWork = services.GetRequiredService<ILlmChatUnitOfWork>();
        var writer = services.GetRequiredService<LlmChatDefinitionApplicationService>();
        var cause = new InjectedCreateFailure();
        var admission = CreateCommand();
        var callback = false;
        var thrown = await Record.ExceptionAsync(() => unitOfWork.ExecuteAsync(async token => {
            try {
                await unitOfWork.ExecuteAsync<bool>(async nestedToken => {
                    var created = await writer.CreateOnceAsync(admission, nestedToken);
                    Assert.True(created.IsSuccess);
                    unitOfWork.RegisterPostCommit(() => callback = true);
                    throw cause;
                }, token);
            } catch (InjectedCreateFailure) when (swallow) {
            }

            return true;
        }));
        if (swallow) {
            Assert.Same(cause, Assert.IsType<InvalidOperationException>(thrown).InnerException);
        } else {
            Assert.Same(cause, thrown);
        }

        Assert.False(callback);
        await AssertCountsAsync(application, 0, 0);
        var retried = await writer.CreateOnceAsync(admission);
        Assert.True(retried.IsSuccess);
        await AssertCountsAsync(application, 1, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostgreSql_owner_commit_and_file_journal_acknowledgement_gap_preserve_one_original_effect(bool fileCheckpointCommitted) {
        await using var database = ReceiptDatabase.Create("simple-chat-journal-gap");
        await using var first = await database.OpenAsync(new Resolver());
        var profile = first.Services.GetRequiredService<IDatabaseRuntimeState>().GetSnapshot();
        await using var fixture = await AgentToolAdmissionJournalFixture.CreateAsync(
            profileBinding: new(profile.ActiveProfileId!.Value, profile.ActiveFingerprint!, new(profile.Generation)), includeRecoveryInput: true);
        var codec = new HrSimpleChatProposalCodec();
        var payload = codec.PrepareCreate(CreateCommand().Definition);
        AgentToolBatchId batchId;
        AgentToolBusinessIntentId intentId;
        LlmChatDefinitionCreateReceipt original;
        var failCheckpoint = false;
        var initial = fixture.NewJournal(fixture.NewStore(stage => {
            if (failCheckpoint && stage == ExistingRunDetailCommitStage.RunPersisted) {
                failCheckpoint = false;
                throw new IOException("Lost file checkpoint acknowledgement after the owner committed.");
            }
        }));
        await using (var lease = await initial.AcquireRunAsync(fixture.Session, default)) {
            using var bound = lease.Bind();
            var segment = await initial.BeginSegmentAsync(lease, AgentToolAdmissionJournalFixture.Envelope(), null, default);
            var admitted = await initial.AdmitBatchAsync(lease, payload.Digest, AgentToolAdmissionJournalFixture.Envelope(),
                [new("diagnostic-call", payload, true)], default);
            var batch = Assert.Single(admitted.Batches);
            batchId = batch.Id;
            intentId = Assert.Single(batch.Proposals).IntentId;
            var pending = await initial.SaveApprovalCheckpointAsync(lease, segment.Segments[0].Id,
                AgentToolAdmissionJournalFixture.Envelope(), "{}",
                [new("sdk-approval", "diagnostic-call", payload.ToolName, "function", "Review", payload.ArgumentsJson)], default);
            await fixture.ApproveAsync(pending);
            var claim = await initial.ClaimInvocationAsync(lease, batchId, "diagnostic-call", payload, default);
            using var invocation = claim.Bind();
            var admission = await initial.RequireInvocationAsync(fixture.Session, payload.ToolName, payload.Digest, default);
            var key = new LlmChatDefinitionCreateKey(new(HrSimpleChatToolPolicy.CreateProducer,
                fixture.Agent.Id.ToString("N"), $"agent-chat:{fixture.Session.ChatSessionId:N}"), new(admission.IntentId.Value));
            await using var ownerScope = first.Services.CreateAsyncScope();
            var created = await ownerScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>()
                .CreateOnceAsync(new(key, codec.Read<CreateLlmChatDefinitionCommand>(payload)));
            Assert.True(created.IsSuccess);
            Assert.False(created.Value!.WasReplay);
            original = created.Value.Receipt;
            await using (var persisted = await first.Services.GetRequiredService<IDbContextFactory<SimpleChatsDbContext>>().CreateDbContextAsync()) {
                Assert.Equal(payload.Digest.Value, (await persisted.Set<LlmChatDefinitionCreateReceiptRow>().SingleAsync()).SemanticFingerprint);
            }
            if (fileCheckpointCommitted) {
                failCheckpoint = true;
                await Assert.ThrowsAsync<IOException>(() => initial.CompleteInvocationAsync(claim,
                    AgentToolAdmissionJournalFixture.Envelope(JsonSerializer.Serialize(original)), AgentToolEffectState.Committed, default));
            }
        }

        await AssertCountsAsync(first, 1, 1);
        var unavailable = new Resolver { Reject = true };
        await using var restartedOwner = await database.OpenAsync(unavailable);
        var restarted = fixture.NewJournal(fixture.NewStore());
        await using (var lease = await restarted.AcquireRunAsync(fixture.Session, default)) {
            using var bound = lease.Bind();
            var saved = await restarted.ReadAsync(lease, default);
            var proposal = Assert.Single(Assert.Single(saved.Batches).Proposals);
            Assert.Equal(intentId, proposal.IntentId);
            Assert.Equal(payload, proposal.Payload);
            var claim = await restarted.ClaimInvocationAsync(lease, batchId, "diagnostic-call", payload, default);
            using var invocation = claim.Bind();
            var admission = await restarted.RequireInvocationAsync(fixture.Session, payload.ToolName, payload.Digest, default);
            Assert.Equal(original.Key.IntentId.Value, admission.IntentId.Value);
            LlmChatDefinitionCreateReceipt recovered;
            if (claim.Proposal.State == AgentToolProposalState.Completed) {
                recovered = JsonSerializer.Deserialize<LlmChatDefinitionCreateReceipt>(claim.Proposal.Result!.PayloadJson)!;
            } else {
                await using var ownerScope = restartedOwner.Services.CreateAsyncScope();
                var replayed = await ownerScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>()
                    .CreateOnceAsync(new(original.Key, codec.Read<CreateLlmChatDefinitionCommand>(proposal.Payload)));
                Assert.True(replayed.IsSuccess);
                Assert.True(replayed.Value!.WasReplay);
                recovered = replayed.Value.Receipt;
                await restarted.CompleteInvocationAsync(claim, AgentToolAdmissionJournalFixture.Envelope(JsonSerializer.Serialize(recovered)),
                    AgentToolEffectState.Committed, default);
            }

            Assert.Equal(original, recovered);
        }

        Assert.Equal(0, unavailable.Calls);
        await AssertCountsAsync(restartedOwner, 1, 1);
        var final = await fixture.NewStore().GetExecutionRunAsync(fixture.Session.ExecutionRunId);
        Assert.Equal(AgentToolProposalState.Completed, Assert.Single(Assert.Single(final!.ToolAdmission!.Batches).Proposals).State);
        Assert.Equal(fixture.Detail.ChatSession!.Messages, (await fixture.NewStore().GetExecutionRunDetailAsync(final.Id))!.ChatSession!.Messages);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Cancelled_hr_reconciliation_reads_real_owner_receipts_and_keeps_an_in_flight_commit_unknown(bool inFlightCommit)
        => VerifyCancelledReceiptAsync(inFlightCommit, CachedReceiptReadChange.None);

    public enum CachedReceiptReadChange { None, ProjectReadRevoked, ReceiptCapabilityRevoked, OwnerReceiptUnavailable }

    [Theory]
    [InlineData(CachedReceiptReadChange.ProjectReadRevoked)]
    [InlineData(CachedReceiptReadChange.ReceiptCapabilityRevoked)]
    [InlineData(CachedReceiptReadChange.OwnerReceiptUnavailable)]
    public Task Cached_hr_receipt_requires_current_read_and_exact_capability_without_losing_durable_evidence(CachedReceiptReadChange change)
        => VerifyCancelledReceiptAsync(inFlightCommit: false, change);

    [Theory]
    [InlineData(CachedReceiptReadChange.ProjectReadRevoked)]
    [InlineData(CachedReceiptReadChange.ReceiptCapabilityRevoked)]
    [InlineData(CachedReceiptReadChange.OwnerReceiptUnavailable)]
    public async Task Completed_tool_result_revalidates_the_real_owner_receipt_and_saved_source_without_repeating_create(CachedReceiptReadChange change) {
        await using var database = ReceiptDatabase.Create("simple-chat-completed-result");
        await using var originalOwner = await database.OpenAsync(new Resolver());
        var profile = originalOwner.Services.GetRequiredService<IDatabaseRuntimeState>().GetSnapshot();
        await using var fixture = await AgentToolAdmissionJournalFixture.CreateAsync(
            profileBinding: new(profile.ActiveProfileId!.Value, profile.ActiveFingerprint!, new(profile.Generation)),
            includeRecoveryInput: true, managedHr: true,
            transientContext: new("Original project scope.", WorkspaceScopeDescriptor.Project(Guid.NewGuid().ToString("D"))));
        var codec = new HrSimpleChatProposalCodec();
        var payload = codec.PrepareCreate(CreateCommand().Definition);
        var initialJournal = fixture.NewJournal();
        AgentToolResultDisclosure disclosure;
        AgentToolProtocolEnvelope resultEnvelope;
        await using (var lease = await initialJournal.AcquireRunAsync(fixture.Session, default)) {
            using var bound = lease.Bind();
            var segment = await initialJournal.BeginSegmentAsync(lease, AgentToolAdmissionJournalFixture.Envelope(), null, default);
            var admitted = await initialJournal.AdmitBatchAsync(lease, payload.Digest, AgentToolAdmissionJournalFixture.Envelope(),
                [new("original-call", payload, true)], default);
            var batch = Assert.Single(admitted.Batches);
            var approvals = await initialJournal.SaveApprovalCheckpointAsync(lease, segment.Segments[0].Id,
                AgentToolAdmissionJournalFixture.Envelope(), "{}",
                [new("approval", "original-call", payload.ToolName, "function", "Review", payload.ArgumentsJson)], default);
            await fixture.ApproveAsync(approvals);
            var claim = await initialJournal.ClaimInvocationAsync(lease, batch.Id, "original-call", payload, default);
            await using var scope = originalOwner.Services.CreateAsyncScope();
            var key = new LlmChatDefinitionCreateKey(new(HrSimpleChatToolPolicy.CreateProducer, fixture.Agent.Id.ToString("N"),
                $"agent-chat:{fixture.Session.ChatSessionId:N}"), new(claim.Proposal.IntentId.Value));
            var result = await scope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>()
                .CreateOnceAsync(new(key, codec.Read<CreateLlmChatDefinitionCommand>(payload)));
            Assert.True(result.IsSuccess);
            var receipt = result.Value!.Receipt;
            var response = new HrSimpleChatCreateResponse(new(receipt.Key.IntentId.Value, receipt.DefinitionId.Value,
                receipt.DefinitionRevision.Value, receipt.OriginalConcurrencyToken, receipt.CreatedAtUtc), result.Value.WasReplay);
            var json = JsonSerializer.SerializeToElement(response, HrSimpleChatProposalCodec.SerializerOptions);
            resultEnvelope = AgentToolProtocolEnvelope.Create("fixture-owner-result", 1, json.GetRawText());
            await initialJournal.CompleteInvocationAsync(claim, resultEnvelope, AgentToolEffectState.Committed, default);
            disclosure = new(claim.Proposal.IntentId, payload, AgentToolEffectState.Committed, json);
        }

        var unavailable = new Resolver { Reject = true };
        await using var restartedOwner = await database.OpenAsync(unavailable);
        await using var lookupScope = restartedOwner.Services.CreateAsyncScope();
        var store = fixture.NewStore();
        var journal = fixture.NewJournal(store);
        var receipts = new ReadOnlyReceiptService(lookupScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>());
        var authority = new ReceiptAuthority(fixture);
        var administration = new HrSimpleChatAdministration(
            lookupScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionApplicationService>(), receipts,
            lookupScope.ServiceProvider.GetRequiredService<ILlmChatProviderResolver>(),
            lookupScope.ServiceProvider.GetRequiredService<ILlmChatRuntimeLeaseFactory>(),
            lookupScope.ServiceProvider.GetRequiredService<ILlmChatOperationScopeAccessor>(),
            new HrSimpleChatRuntimeAuthorization(store, store, journal, authority), codec);
        var context = new AgentRuntimeToolProviderContext(fixture.Agent, fixture.Provider,
            (await store.LoadCatalogSnapshotAsync()).Catalog.Capabilities, false, AgentRuntimeToolProviderPurpose.InteractiveChat,
            string.Empty, AgentRuntimeContextIntent.Empty with { Purpose = AgentRuntimeContextPurpose.InteractiveChat },
            new Dictionary<string, string>()) {
            Governance = AgentTurnContextMetadata.TryReadExecutionGovernanceSnapshot(fixture.Detail.Run.MetadataJson),
            AdmittedToolSession = fixture.Session
        };
        var acquire = new HrSimpleChatRuntimeToolProvider(administration).GetToolMetadata(context)
            .Single(metadata => metadata.ToolName == payload.ToolName).AuthorizeResultDisclosureAsync!;
        await using var disclosureLease = await journal.AcquireRunAsync(fixture.Session, default);
        using var disclosureScope = disclosureLease.Bind();
        await using (await acquire(disclosure, default)) { }
        Assert.Equal(1, receipts.Reads);
        var receiptKey = HrSimpleChatToolPolicy.Get(HrSimpleChatOperation.Receipt).CapabilityKey;
        var originalAssignment = fixture.Agent.Capabilities.Single(assignment => assignment.CapabilityKey == receiptKey);
        if (change == CachedReceiptReadChange.ProjectReadRevoked) {
            authority.ReadAllowed = false;
        } else if (change == CachedReceiptReadChange.ReceiptCapabilityRevoked) {
            await store.UpdateCatalogAsync(catalog => catalog with {
                Agents = catalog.Agents.Select(agent => agent.Id == fixture.Agent.Id ? agent with {
                    ConfigurationJson = AgentManagedSeedCustomizationMetadata.MarkCustomized(agent.ConfigurationJson),
                    Capabilities = agent.Capabilities.Where(assignment => assignment.CapabilityKey != receiptKey).ToArray()
                } : agent).ToArray()
            });
            Assert.DoesNotContain((await fixture.NewStore().LoadCatalogSnapshotAsync()).Catalog.Agents.Single(agent => agent.Id == fixture.Agent.Id)
                .Capabilities, assignment => assignment.CapabilityKey == receiptKey);
        } else {
            receipts.ReturnMissing = true;
        }
        await Assert.ThrowsAsync<HrSimpleChatAdministrationException>(async () => await acquire(disclosure, default));
        Assert.Equal(change == CachedReceiptReadChange.OwnerReceiptUnavailable ? 2 : 1, receipts.Reads);
        var retained = Assert.Single(Assert.Single((await fixture.NewStore().GetExecutionRunAsync(fixture.Session.ExecutionRunId))!
            .ToolAdmission!.Batches).Proposals);
        Assert.Equal(AgentToolEffectState.Committed, retained.EffectState);
        Assert.Equal(resultEnvelope, retained.Result);

        authority.ReadAllowed = true;
        receipts.ReturnMissing = false;
        if (change == CachedReceiptReadChange.ReceiptCapabilityRevoked) {
            await store.UpdateCatalogAsync(catalog => catalog with {
                Agents = catalog.Agents.Select(agent => agent.Id == fixture.Agent.Id ? agent with {
                    Capabilities = [.. agent.Capabilities, originalAssignment]
                } : agent).ToArray()
            });
        }
        await using (await acquire(disclosure, default)) { }
        Assert.Equal(0, unavailable.Calls);
        await AssertCountsAsync(restartedOwner, 1, 1);
    }

    private static async Task VerifyCancelledReceiptAsync(bool inFlightCommit, CachedReceiptReadChange cachedReadChange) {
        await using var database = ReceiptDatabase.Create("simple-chat-cancelled-receipt");
        var resolver = new Resolver { Pause = inFlightCommit };
        await using var originalOwner = await database.OpenAsync(resolver);
        var profile = originalOwner.Services.GetRequiredService<IDatabaseRuntimeState>().GetSnapshot();
        await using var fixture = await AgentToolAdmissionJournalFixture.CreateAsync(
            profileBinding: new(profile.ActiveProfileId!.Value, profile.ActiveFingerprint!, new(profile.Generation)),
            includeRecoveryInput: true, managedHr: true,
            transientContext: new("Original HR project context.", WorkspaceScopeDescriptor.Project(Guid.NewGuid().ToString("D"))));
        var codec = new HrSimpleChatProposalCodec();
        var payload = codec.PrepareCreate(CreateCommand().Definition);
        var originalJournal = fixture.NewJournal();
        AgentToolBusinessIntentId intent;
        await using (var lease = await originalJournal.AcquireRunAsync(fixture.Session, default)) {
            using var bound = lease.Bind();
            var segment = await originalJournal.BeginSegmentAsync(lease, AgentToolAdmissionJournalFixture.Envelope(), null, default);
            var admitted = await originalJournal.AdmitBatchAsync(lease, payload.Digest, AgentToolAdmissionJournalFixture.Envelope(),
                [new("original-call", payload, true)], default);
            var batch = Assert.Single(admitted.Batches);
            intent = Assert.Single(batch.Proposals).IntentId;
            var approvals = await originalJournal.SaveApprovalCheckpointAsync(lease, segment.Segments[0].Id,
                AgentToolAdmissionJournalFixture.Envelope(), "{}",
                [new("approval", "original-call", payload.ToolName, "function", "Review", payload.ArgumentsJson)], default);
            await fixture.ApproveAsync(approvals);
            await originalJournal.ClaimInvocationAsync(lease, batch.Id, "original-call", payload, default);
        }

        var command = new CreateLlmChatDefinitionOnceCommand(new(new(HrSimpleChatToolPolicy.CreateProducer,
            fixture.Agent.Id.ToString("N"), $"agent-chat:{fixture.Session.ChatSessionId:N}"), new(intent.Value)),
            codec.Read<CreateLlmChatDefinitionCommand>(payload));
        await using var effectScope = originalOwner.Services.CreateAsyncScope();
        var originalWrite = effectScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>().CreateOnceAsync(command);
        try {
            await resolver.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (!inFlightCommit) {
                Assert.True((await originalWrite).IsSuccess);
            }

            await ((ISandboxWorkspaceExecutionRunMutationStore)fixture.Store).UpdateExecutionRunDetailAsync(fixture.Session.ExecutionRunId,
                current => current with { Run = current.Run with { State = ExecutionState.Failed, Outcome = RunOutcome.Cancelled,
                    CompletedAtUtc = DateTimeOffset.UtcNow, Revision = current.Run.Revision + 1 } });
            var unavailable = new Resolver { Reject = true };
            await using var restartedOwner = await database.OpenAsync(unavailable);
            await using var lookupScope = restartedOwner.Services.CreateAsyncScope();
            var restartedStore = fixture.NewStore();
            var journal = fixture.NewJournal(restartedStore);
            var catalog = DispatchProxy.Create<ISandboxWorkspaceCatalogStore, ReceiptCatalogProxy>();
            var catalogProxy = (ReceiptCatalogProxy)(object)catalog;
            catalogProxy.Store = restartedStore;
            var receipts = new ReadOnlyReceiptService(lookupScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionCreateReceiptService>());
            var authority = new ReceiptAuthority(fixture);
            var authorization = new HrSimpleChatRuntimeAuthorization(catalog, restartedStore, journal, authority);
            var administration = new HrSimpleChatAdministration(
                lookupScope.ServiceProvider.GetRequiredService<ILlmChatDefinitionApplicationService>(), receipts,
                lookupScope.ServiceProvider.GetRequiredService<ILlmChatProviderResolver>(),
                lookupScope.ServiceProvider.GetRequiredService<ILlmChatRuntimeLeaseFactory>(),
                lookupScope.ServiceProvider.GetRequiredService<ILlmChatOperationScopeAccessor>(), authorization, codec);
            IAgentToolReceiptReconciliationProvider provider = new HrSimpleChatRuntimeToolProvider(administration);
            await using (var lease = await journal.AcquireCancelledReconciliationAsync(fixture.Session, default)) {
                using var bound = lease.Bind();
                catalogProxy.AllowReceipt = false;
                var denied = await journal.ReconcileCancelledAsync(lease, [provider], true, default);
                Assert.True(denied.HasUnknownEffects);
                Assert.Equal(AgentToolCancellationReason.CurrentAccessDenied, Assert.Single(denied.Outcomes).Cancellation!.Reason);
                Assert.Equal(0, receipts.Reads);
                catalogProxy.AllowReceipt = true;
                var first = await journal.ReconcileCancelledAsync(lease, [provider], true, default);
                Assert.Equal(inFlightCommit, first.HasUnknownEffects);
                Assert.Equal(inFlightCommit ? AgentToolEffectState.Unknown : AgentToolEffectState.Committed,
                    Assert.Single(first.Outcomes).EffectState);
                Assert.Equal(1, receipts.Reads);
                Assert.False(ExecutionRunSessionConcurrencyPolicy.BlocksSession((await restartedStore.GetExecutionRunAsync(fixture.Session.ExecutionRunId))!));
                if (inFlightCommit) {
                    Assert.False(originalWrite.IsCompleted);
                    Assert.Null(Assert.Single(first.Outcomes).Cancellation!.Receipt);
                    resolver.Release.TrySetResult();
                    Assert.True((await originalWrite).IsSuccess);
                    var later = await journal.ReconcileCancelledAsync(lease, [provider], true, default);
                    Assert.False(later.HasUnknownEffects);
                    Assert.Equal(AgentToolCancellationDisposition.ReceiptCommitted, Assert.Single(later.Outcomes).Cancellation!.Disposition);
                    Assert.Equal(2, receipts.Reads);
                }

                if (cachedReadChange != CachedReceiptReadChange.None) {
                    var originalProposal = Assert.Single(Assert.Single((await fixture.NewStore().GetExecutionRunAsync(
                        fixture.Session.ExecutionRunId))!.ToolAdmission!.Batches).Proposals);
                    Assert.Equal(AgentToolEffectState.Committed, originalProposal.EffectState);
                    var originalReceipt = originalProposal.Cancellation!;
                    var receiptKey = HrSimpleChatToolPolicy.Get(HrSimpleChatOperation.Receipt).CapabilityKey;
                    var originalAssignment = Assert.Single(fixture.Agent.Capabilities, assignment => assignment.CapabilityKey == receiptKey);
                    if (cachedReadChange == CachedReceiptReadChange.ProjectReadRevoked) {
                        authority.ReadAllowed = false;
                    } else if (cachedReadChange == CachedReceiptReadChange.ReceiptCapabilityRevoked) {
                        await fixture.NewStore().UpdateCatalogAsync(current => current with {
                            Agents = current.Agents.Select(agent => agent.Id == fixture.Agent.Id ? agent with {
                                ConfigurationJson = AgentManagedSeedCustomizationMetadata.MarkCustomized(agent.ConfigurationJson),
                                Capabilities = agent.Capabilities.Where(assignment => assignment.CapabilityKey != receiptKey).ToArray()
                            } : agent).ToArray()
                        });
                        var currentCatalog = await fixture.NewStore().LoadCatalogSnapshotAsync();
                        Assert.DoesNotContain(currentCatalog.Catalog.Agents.Single(agent => agent.Id == fixture.Agent.Id).Capabilities,
                            assignment => assignment.CapabilityKey == receiptKey);
                    } else {
                        receipts.ReturnMissing = true;
                    }

                    var readsBeforeDenial = receipts.Reads;
                    var disclosureDenied = await Assert.ThrowsAsync<AgentToolAdmissionException>(() => journal.ReconcileCancelledAsync(
                        lease, [provider], currentReadAllowed: true, CancellationToken.None));
                    Assert.Equal(cachedReadChange == CachedReceiptReadChange.OwnerReceiptUnavailable
                        ? "tool-admission.receipt-read-unavailable" : "tool-admission.receipt-read-denied", disclosureDenied.Code);
                    Assert.DoesNotContain(originalReceipt.CommittedEffect!.SourceId, disclosureDenied.Message, StringComparison.Ordinal);
                    Assert.Equal(readsBeforeDenial + (cachedReadChange == CachedReceiptReadChange.OwnerReceiptUnavailable ? 1 : 0), receipts.Reads);
                    var retainedProposal = Assert.Single(Assert.Single((await fixture.NewStore().GetExecutionRunAsync(
                        fixture.Session.ExecutionRunId))!.ToolAdmission!.Batches).Proposals);
                    Assert.Equal(AgentToolEffectState.Committed, retainedProposal.EffectState);
                    Assert.Equal(originalReceipt, retainedProposal.Cancellation);
                    Assert.False(ExecutionRunSessionConcurrencyPolicy.BlocksSession((await fixture.NewStore().GetExecutionRunAsync(
                        fixture.Session.ExecutionRunId))!));

                    authority.ReadAllowed = true;
                    receipts.ReturnMissing = false;
                    if (cachedReadChange == CachedReceiptReadChange.ReceiptCapabilityRevoked) {
                        await fixture.NewStore().UpdateCatalogAsync(current => current with {
                            Agents = current.Agents.Select(agent => agent.Id == fixture.Agent.Id ? agent with {
                                Capabilities = [.. agent.Capabilities, originalAssignment]
                            } : agent).ToArray()
                        });
                    }

                    var readsBeforeRestore = receipts.Reads;
                    var restored = await journal.ReconcileCancelledAsync(lease, [provider], currentReadAllowed: true, CancellationToken.None);
                    Assert.Equal(originalReceipt, Assert.Single(restored.Outcomes).Cancellation);
                    Assert.Equal(AgentToolEffectState.Committed, Assert.Single(restored.Outcomes).EffectState);
                    Assert.False(restored.HasUnknownEffects);
                    Assert.Equal(readsBeforeRestore + 1, receipts.Reads);
                    await AssertCountsAsync(restartedOwner, 1, 1);
                }
            }

            var saved = (await fixture.NewStore().GetExecutionRunAsync(fixture.Session.ExecutionRunId))!;
            var reconciled = Assert.Single(Assert.Single(saved.ToolAdmission!.Batches).Proposals);
            var identity = JsonSerializer.Deserialize<HrSimpleChatOriginalIdentity>(reconciled.Cancellation!.Receipt!.PayloadJson,
                HrSimpleChatProposalCodec.SerializerOptions)!;
            var original = (await originalWrite).Value!.Receipt;
            Assert.Equal(intent.Value, identity.IntentId);
            Assert.Equal(original.DefinitionId.Value, identity.DefinitionId);
            Assert.Equal(original.DefinitionRevision.Value, identity.DefinitionRevision);
            Assert.Equal(RunOutcome.Cancelled, saved.Outcome);
            Assert.DoesNotContain("Original prompt", reconciled.Cancellation.Receipt.PayloadJson, StringComparison.Ordinal);
            Assert.Equal(0, unavailable.Calls);
            await AssertCountsAsync(restartedOwner, 1, 1);
        } finally {
            resolver.Release.TrySetResult();
            await originalWrite;
        }
    }

    private sealed class ReadOnlyReceiptService(ILlmChatDefinitionCreateReceiptService owner) : ILlmChatDefinitionCreateReceiptService {
        public int Reads { get; private set; }
        public bool ReturnMissing { get; set; }
        public Task<Result<LlmChatDefinitionCreateResponse>> CreateOnceAsync(CreateLlmChatDefinitionOnceCommand command,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Cancellation reconciliation cannot create an effect.");
        public Task<Result<LlmChatDefinitionCreateReceipt?>> FindReceiptAsync(LlmChatDefinitionCreateKey key,
            CancellationToken cancellationToken = default) {
            Reads++;
            return ReturnMissing
                ? Task.FromResult(Result<LlmChatDefinitionCreateReceipt?>.Success(null))
                : owner.FindReceiptAsync(key, cancellationToken);
        }
    }

    public class ReceiptCatalogProxy : DispatchProxy {
        public FileSandboxWorkspaceStore Store { get; set; } = null!;
        public bool AllowReceipt { get; set; } = true;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod!.Name switch {
                nameof(ISandboxWorkspaceCatalogStore.LoadCatalogSnapshotAsync) => ReadSnapshotAsync(),
                _ => throw new InvalidOperationException($"Unexpected workspace call: {targetMethod.Name}")
            };

        private async Task<SandboxWorkspaceCatalogSnapshot> ReadSnapshotAsync() {
            var snapshot = await Store.LoadCatalogSnapshotAsync();
            var key = HrSimpleChatToolPolicy.Get(HrSimpleChatOperation.Receipt).CapabilityKey;
            var agents = snapshot.Catalog.Agents.Select(agent => AllowReceipt ? agent : agent with {
                Capabilities = agent.Capabilities.Where(assignment => assignment.CapabilityKey != key).ToArray()
            }).ToArray();
            return snapshot with { Catalog = snapshot.Catalog with { Agents = agents } };
        }
    }

    private sealed class ReceiptAuthority(AgentToolAdmissionJournalFixture fixture) : IAgentExecutionAuthorityResolver {
        public bool ReadAllowed { get; set; } = true;

        public ValueTask<AgentExecutionAuthorityRecord> ResolveAsync(AgentExecutionAuthorityResolutionRequest request,
            CancellationToken cancellationToken = default) {
            Assert.Equal(fixture.Agent.Id, request.AgentId);
            Assert.Null(request.UiAccessHint);
            var original = AgentTurnContextMetadata.TryReadExecutionGovernanceSnapshot(fixture.Detail.Run.MetadataJson)!;
            Assert.Equal(original.WorkspaceScope, request.ObservedWorkspaceScope);
            return ValueTask.FromResult(new AgentExecutionAuthorityRecord(AgentExecutionAuthorityId.Create(), fixture.Agent.Id,
                fixture.Profile.ProfileId, fixture.Profile.Generation, original.WorkspaceScope, ReadAllowed, false,
                "current-receipt-policy", "current-receipt-authority", DateTimeOffset.UtcNow,
                allowedCapabilityKeys: [HrSimpleChatToolPolicy.Get(HrSimpleChatOperation.Receipt).CapabilityKey]));
        }
    }

    private static LlmChatDefinitionCreateKey NewKey()
        => new(new("producer", "operator", "history"), new(Guid.NewGuid()));

    private static async Task RefreshProvidersAsync(TestApplication application) {
        foreach (var initializer in application.Services.GetServices<IProviderRuntimeProfileSnapshotInitializer>()) {
            await initializer.InitializeAsync();
        }
    }

    private static CreateLlmChatDefinitionOnceCommand CreateCommand()
        => new(NewKey(), new("Owner-created chat", "Original summary", "https://example.invalid/avatar.png",
            "Original prompt", Guid.NewGuid(), "fixture-model",
            new LlmModelSettings(0.3, "{\"a\":1,\"b\":{\"x\":1,\"y\":2}}") { ThinkingEffort = AgentReasoningEffortLevel.Medium },
            TimeSpan.FromSeconds(15),
            new(true, "{\"type\":\"object\",\"properties\":{\"answer\":{\"type\":\"string\"}}}", "answer", "Answer schema"),
            "Initial reason", ["alpha", "beta"]));

    private static IDisposable PushExecution(IServiceProvider services) {
        var runtime = services.GetRequiredService<IDatabaseRuntimeState>().GetSnapshot();
        return services.GetRequiredService<ILlmChatOperationScopeAccessor>().Push(new(
            LlmChatOperationId.New(), new(runtime.ActiveProfileId!.Value, runtime.ActiveFingerprint!, runtime.Generation)));
    }

    private static async Task AssertCountsAsync(TestApplication application, int definitions, int receipts, int? revisions = null) {
        await using var owner = await application.Services.GetRequiredService<IDbContextFactory<SimpleChatsDbContext>>().CreateDbContextAsync();
        Assert.Equal(definitions, await owner.Set<LlmChatDefinitionRow>().CountAsync());
        Assert.Equal(revisions ?? definitions, await owner.Set<LlmChatDefinitionRevisionRow>().CountAsync());
        Assert.Equal(receipts, await owner.Set<LlmChatDefinitionCreateReceiptRow>().CountAsync());
        Assert.Empty(await owner.Set<LlmChatConversationRow>().ToArrayAsync());
        Assert.Empty(await owner.Set<LlmChatTranscriptRow>().ToArrayAsync());
        Assert.Empty(await owner.Set<LlmChatOperationRow>().ToArrayAsync());
    }

    private sealed class ReceiptDatabase : IAsyncDisposable {
        private readonly CanDoItAllTestEnvironment environment;
        private readonly TestDatabaseProfile profile;

        private ReceiptDatabase(string key) {
            environment = CanDoItAllTestEnvironment.Create(key);
            profile = environment.CreatePostgreSqlProfile("owner");
        }

        public static ReceiptDatabase Create(string key) => new(key);

        public Task<TestApplication> OpenAsync(Resolver? resolver, ClaimCommands? commands = null,
            FlushFailure? failure = null, Exception? acknowledgementFailure = null)
            => TestApplication.CreateAsync(new TestHarnessOptions {
                TestEnvironment = environment,
                ActiveProfile = profile,
                ConfigureServices = services => {
                    if (resolver is not null) {
                        services.AddSingleton<ILlmChatProviderResolver>(resolver);
                    }
                    if (commands is not null || failure is not null) {
                        services.AddScoped(provider => {
                            var options = new DbContextOptionsBuilder<SimpleChatsDbContext>(
                                provider.GetRequiredService<DbContextOptions<SimpleChatsDbContext>>());
                            if (commands is not null) {
                                options.AddInterceptors(commands);
                            }

                            if (failure is not null) {
                                options.AddInterceptors(failure);
                            }

                            return new SimpleChatsDbContext(options.Options);
                        });
                    }

                    if (acknowledgementFailure is not null) {
                        services.AddScoped<ILlmChatCommitFence>(provider => new LostAcknowledgementFence(
                            new DatabaseProfileLlmChatCommitFence(provider.GetRequiredService<IDatabaseRuntimeWriteFence>(),
                                provider.GetRequiredService<ILlmChatOperationScopeAccessor>()), acknowledgementFailure));
                    }
                }
            });

        public ValueTask DisposeAsync() => environment.DisposeAsync();
    }

    private sealed class Resolver : ILlmChatProviderResolver {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public bool Reject { get; set; }
        public bool Pause { get; init; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<Result<LlmChatResolvedProvider>> ResolveAsync(Guid providerProfileId, string model,
            AgentReasoningEffortLevel? thinkingEffort, CancellationToken cancellationToken = default) {
            Interlocked.Increment(ref calls);
            Entered.TrySetResult();
            if (Pause) {
                await Release.Task.WaitAsync(cancellationToken);
            }

            if (Reject) {
                return Result<LlmChatResolvedProvider>.Failure(new Error(LlmChatErrorCodes.ProviderNotFound,
                    "The current provider configuration is unavailable."));
            }

            var capability = new ProviderModelThinkingEffortCapability(model,
                AgentThinkingEffortSupportStatus.Supported, AgentThinkingEffortCapabilitySource.Defined,
                Enum.GetValues<AgentReasoningEffortLevel>());
            return Result<LlmChatResolvedProvider>.Success(new(providerProfileId, "Local fixture provider",
                ProviderKind.OpenAi, model, capability, AgentReasoningEffortLevel.Medium));
        }

        public Task<Result<IReadOnlyList<LlmChatProviderOption>>> ListOptionsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Result<IReadOnlyList<LlmChatProviderOption>>.Success([]));
    }

    private sealed class ClaimCommands : DbCommandInterceptor {
        public TaskCompletionSource Attempted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public DbTransaction? Transaction { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) {
            if (command.CommandText.Contains("INSERT INTO \"LlmChats_DefinitionCreateReceipts\"", StringComparison.Ordinal)) {
                Transaction = command.Transaction;
                Attempted.TrySetResult();
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class FlushFailure(ClaimCommands commands, bool afterFlush) : SaveChangesInterceptor {
        public bool Armed { get; set; } = true;
        public bool SawDefinition { get; private set; }
        public bool SawSameTransaction { get; private set; }
        public Guid AttemptedId { get; private set; }
        public InjectedCreateFailure Failure { get; } = new();

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default) {
            if (!afterFlush) {
                Fail(eventData.Context);
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default) {
            if (afterFlush) {
                Fail(eventData.Context);
            }

            return ValueTask.FromResult(result);
        }

        private void Fail(DbContext? context) {
            if (!Armed || context is not SimpleChatsDbContext owner || commands.Transaction is null) {
                return;
            }

            var created = owner.ChangeTracker.Entries<LlmChatDefinitionRow>()
                .Single(entry => entry.Entity.Name == "Owner-created chat");
            AttemptedId = created.Entity.Id;
            SawDefinition = true;
            SawSameTransaction = ReferenceEquals(commands.Transaction, owner.Database.CurrentTransaction!.GetDbTransaction());
            Armed = false;
            throw Failure;
        }
    }

    private sealed class LostAcknowledgementFence(ILlmChatCommitFence inner, Exception failure) : ILlmChatCommitFence {
        public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default) {
            await inner.ExecuteAsync(operation, cancellationToken);
            throw failure;
        }
    }

    private sealed class InjectedCreateFailure : Exception;
    private sealed class AcknowledgementLostException : Exception;
}
