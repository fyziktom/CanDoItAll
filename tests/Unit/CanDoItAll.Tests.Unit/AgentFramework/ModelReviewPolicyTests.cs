using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers.UI;
using CanDoItAll.Editing;
using CanDoItAll.Infrastructure;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using Microsoft.AspNetCore.DataProtection;
using ProviderProfile = CanDoItAll.AgentFramework.Models.ProviderProfile;
using ProviderKind = CanDoItAll.AgentFramework.Models.ProviderKind;
using Operation = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed class ModelReviewPolicyTests {
    [Fact]
    public async Task Protected_history_survives_reopening_without_replaying_or_disclosing_between_users_or_databases() {
        var directory = Directory.CreateTempSubdirectory("model-review-");
        try {
            var database = Guid.NewGuid();
            var paths = new PhysicalFileSystemPathPolicyFactory();
            var protection = new EphemeralDataProtectionProvider();
            ModelRepairJournal Open(Guid id, string actor = "operator", string fingerprint = "database", long generation = 1) {
                using var grant = new EditingUiGrant(new(new(EditingScopeKind.Dataset, id, generation), EditingOwner.ProviderModelReview),
                    Guid.NewGuid().ToString("N"), actor);
                return new(directory.FullName, id, generation, fingerprint, grant, new DurableFileWriter(paths), protection);
            }

            static ValueTask Allow(CancellationToken token) => ValueTask.CompletedTask;
            var journal = Open(database);
            var attempt = Attempt();
            Assert.Empty(await journal.ReadAsync(default));
            Assert.Empty(directory.GetFileSystemInfos());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                journal.BeginAsync(attempt, _ => throw new UnauthorizedAccessException(), default));
            Assert.Empty(await journal.ReadAsync(default));
            await journal.BeginAsync(attempt, Allow, default);
            var pending = Assert.Single(await Open(database, generation: 2).ReadAsync(default));
            Assert.Equal(attempt, pending.Attempt);
            Assert.Null(pending.State);
            Assert.Null(pending.AcceptedRevision);
            Assert.Empty(await Open(database, "other").ReadAsync(default));
            Assert.Empty(await Open(database, fingerprint: "different").ReadAsync(default));
            Assert.Empty(await Open(Guid.NewGuid()).ReadAsync(default));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Open(database).BeginAsync(attempt, Allow, default));
            var revision = attempt.PreviousRevision.AddMinutes(1);
            await Assert.ThrowsAsync<InvalidOperationException>(() => journal.CompleteAsync(
                attempt with { Requested = "other" }, ModelRepairState.Saved, revision, revision, Allow, default));
            await journal.CompleteAsync(attempt, ModelRepairState.Saved, revision, revision, Allow, default);
            var saved = Assert.Single(await Open(database).ReadAsync(default));
            Assert.Equal(revision, saved.AcceptedRevision);
            Assert.Equal(ModelRepairState.Saved, saved.State);
            await Assert.ThrowsAsync<InvalidOperationException>(() => journal.CompleteAsync(
                attempt, ModelRepairState.Saved, revision, revision, Allow, default));
            var file = Assert.Single(directory.GetFiles("*.bin", SearchOption.AllDirectories));
            var bytes = await File.ReadAllBytesAsync(file.FullName);
            Assert.DoesNotContain(attempt.Requested, System.Text.Encoding.UTF8.GetString(bytes));
            bytes[^1] ^= 1;
            await File.WriteAllBytesAsync(file.FullName, bytes);
            await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => Open(database).ReadAsync(default));
        } finally {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Restore_requires_the_exact_accepted_revision_and_eligible_unchanged_listing_and_rules() {
        var attempt = Attempt();
        var accepted = attempt.PreviousRevision.AddMinutes(2);
        var record = new ModelRepairRecord(attempt, "intent", ModelRepairState.Saved, accepted, accepted);
        var current = Reference with {
            Key = new(ModelUseKind.AgentChat, attempt.Agent), Stored = attempt.Requested, AgentRevision = accepted
        };
        var inventory = new ProviderInventory(ProviderInventoryStatus.Complete,
            [attempt.PreviousListing!, attempt.RequestedListing], accepted);
        var source = new ModelRepairSource(current, attempt.ProviderRevision, inventory);
        var use = ModelReviewPolicy.Evaluate(current, Profile, inventory, Rules, Today);
        Assert.True(record.CanRestore(source, use, Rules.Revision));
        Assert.False((record with { State = null }).CanRestore(source, use, Rules.Revision));
        Assert.False((record with { Attempt = attempt with { Previous = "" } }).CanRestore(source, use, Rules.Revision));
        Assert.False(record.CanRestore(source with { Reference = current with { AgentRevision = accepted.AddTicks(1) } }, use, Rules.Revision));
        Assert.False(record.CanRestore(source with { Revision = Guid.NewGuid() }, use, Rules.Revision));
        Assert.False(record.CanRestore(source, use, "changed"));
        Assert.False(record.CanRestore(source, use with { Choices = [] }, Rules.Revision));
        var changed = inventory with { Models = [attempt.RequestedListing, new(attempt.Previous, Digest: "different")] };
        Assert.False(record.CanRestore(source with { Inventory = changed }, use, Rules.Revision));
        var restore = attempt with {
            Operation = Guid.NewGuid(), Reverses = attempt.Operation, PreviousRevision = accepted, Previous = attempt.Requested,
            Requested = attempt.Previous, PreviousListing = attempt.RequestedListing, RequestedListing = attempt.PreviousListing!
        };
        Assert.True(record.MatchesRestore(restore));
        Assert.False(record.MatchesRestore(restore with { PreviousRevision = accepted.AddTicks(1) }));
        Assert.False(record.MatchesRestore(restore with { RequestedListing = changed.Models[1] }));
        Assert.False(record.MatchesRestore(restore with { Reverses = Guid.NewGuid() }));
    }

    private static ModelRepairAttempt Attempt() => new(Guid.NewGuid(), DateTimeOffset.UnixEpoch, Guid.NewGuid(),
        Profile.Id, Guid.NewGuid(), DateTimeOffset.UnixEpoch, "gpt-6-luna", "gpt-4o", Rules.Revision,
        new("gpt-6-luna"), new("gpt-4o"), null);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Schedule_impact_retains_agent_dependency_tracks_revision_and_stays_read_only(bool pinned) {
        var agent = Reference;
        var version = new WorkflowVersionId(Guid.NewGuid());
        var target = new ScheduledWorkflowTarget(Guid.NewGuid(), Guid.NewGuid(), "Scheduled work", "/scheduler",
            true, new WorkflowId(Guid.NewGuid()), pinned ? version : null);
        var step = agent with {
            Key = new(ModelUseKind.WorkflowAgent, target.Workflow.Value, $"{version.Value:D}/{Guid.NewGuid():D}"),
            Dependency = agent.Key, AgentRevision = null
        };
        var item = ModelReferences.Schedule(target, step);
        var row = ModelReviewPolicy.Evaluate(item, Profile, null, Rules, Today);
        Assert.Equal(ModelUseKind.ScheduledWorkflow, row.Key.Kind);
        Assert.Equal(target.Id, row.Key.Owner);
        Assert.Equal(agent.Key, row.Dependency);
        Assert.Equal(Profile.DefaultModel, row.Effective);
        Assert.Empty(row.Choices);
        Assert.Contains(pinned ? version.Value.ToString("D") : "latest active", item.Guidance, StringComparison.Ordinal);
        var revised = ModelReferences.Schedule(target with { Revision = Guid.NewGuid(), Enabled = false }, step);
        Assert.NotEqual(item.Key, revised.Key);
        Assert.False(revised.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Scheduled_decisions_keep_the_exact_process_protocol_and_do_not_offer_direct_repairs(bool enabled) {
        var use = new ProcessModelUse(Guid.NewGuid(), "Decision", "route", "/scheduler",
            new(Profile.Id, "explicit-model", DecisionProtocol.StructuredChat), 9, true);
        var schedule = new ScheduledProcessUse(Guid.NewGuid(), Guid.NewGuid(), "Nightly", enabled, use);
        var reference = ModelReferences.ScheduledProcess(schedule);
        Assert.Equal(ModelUseKind.ScheduledProcess, reference.Key.Kind);
        Assert.Equal(schedule.Id, reference.Key.Owner);
        Assert.Equal(ModelReferences.Process(use).Key, reference.Dependency);
        Assert.Equal(Operation.Decide, reference.Operation);
        Assert.Equal(use.Target.Protocol, reference.Decision);
        Assert.Equal(use.Target.Model, reference.Stored);
        Assert.Equal(enabled, reference.Active);
        Assert.Empty(ModelReviewPolicy.Evaluate(reference, Profile, null, Rules, Today).Choices);
    }

    private static readonly DateOnly Today = new(2026, 12, 24);
    private static readonly ProviderLifecycleSnapshot Rules = new("test", ProviderLifecycleRules.Find);
    private static readonly ProviderProfile Profile = new(Guid.NewGuid(), "Example provider", ProviderKind.OpenAi,
        "https://api.openai.com/v1", "", "gpt-4o", ProviderTransportKind.Responses, true, true, true, false, false,
        "{}", "", "", null, ["gpt-4o", "gpt-6-luna"]) {
        ModelPrices = [new("gpt-6-luna", 1, 0, 2)]
    };

    private static ModelReference Reference => new(new(ModelUseKind.AgentChat, Guid.NewGuid()), "Agent",
        Profile.Id, "", Operation.CompleteChat, true, true, null, "Agent", DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData("", true)]
    [InlineData("https://api.openai.com", true)]
    [InlineData("https://api.openai.com:443/v1/", true)]
    [InlineData("https://api.openai.com/v1/models", true)]
    [InlineData("http://api.openai.com/v1", false)]
    [InlineData("https://api.openai.com/v1?route=other", false)]
    [InlineData("https://api.openai.com/v1#other", false)]
    [InlineData("https://api.openai.com/v1/../v1", false)]
    [InlineData("https://user@api.openai.com/v1", false)]
    [InlineData("https://api.openai.com:8443/v1", false)]
    [InlineData("https://api.openai.com.other.test/v1", false)]
    [InlineData("https://other.test/v1", false)]
    public void Public_rules_require_exact_https_endpoint(string endpoint, bool expected) =>
        Assert.Equal(expected, ProviderLifecycleRules.IsPublicEndpoint(endpoint));

    [Fact]
    public void Public_retirement_requires_exact_id_operation_and_ownership() {
        Assert.NotNull(ProviderLifecycleRules.Find(Profile, Operation.CompleteChat, "gpt-4o"));
        Assert.Null(ProviderLifecycleRules.Find(Profile, Operation.CompleteChat, "gpt-4o-2024-08-06"));
        Assert.Null(ProviderLifecycleRules.Find(Profile, Operation.GenerateImage, "gpt-4o"));
        Assert.Null(ProviderLifecycleRules.Find(Profile, Operation.SynthesizeRealtimeSpeech, "gpt-4o-mini-tts"));
        Assert.Null(ProviderLifecycleRules.Find(Profile with { Kind = ProviderKind.Ollama }, Operation.CompleteChat, "gpt-4o"));
        Assert.NotNull(ProviderLifecycleRules.Find(Profile with { IsPrivateProvider = true }, Operation.CompleteChat, "gpt-4o"));
        Assert.Null(ProviderLifecycleRules.Find(Profile with { ConnectorPluginKey = "custom" }, Operation.CompleteChat, "gpt-4o"));
    }

    [Fact]
    public void Source_managed_profiles_never_apply_public_rules_or_reveal_unpublished_ids() {
        var profile = Profile with {
            CredentialBinding = new(Guid.NewGuid(), ProviderCredentialPurpose.SourceAccessToken, ProviderCredentialConsumerKind.Source, Guid.NewGuid())
        };
        var row = ModelReviewPolicy.Evaluate(Reference, profile, null, Rules, Today);
        Assert.Empty(row.Choices);
        Assert.Null(row.Retirement);
        Assert.Equal(ModelCheck.Restricted, row.Check);
        Assert.DoesNotContain(profile.DefaultModel, row.Effective, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ProviderInventoryStatus.Unavailable)]
    [InlineData(ProviderInventoryStatus.AccessDenied)]
    [InlineData(ProviderInventoryStatus.Partial)]
    [InlineData(ProviderInventoryStatus.Throttled)]
    public void Uncertain_catalog_cannot_establish_absence_or_offer_a_write(ProviderInventoryStatus status) {
        var row = ModelReviewPolicy.Evaluate(Reference, Profile, new(status, [new("gpt-6-luna")], DateTimeOffset.UnixEpoch), Rules, Today);
        Assert.Equal(ModelCheck.Unavailable, row.Check);
        Assert.True(row.Inherited);
        Assert.Empty(row.Stored);
        Assert.Equal("gpt-4o", row.Effective);
        Assert.NotNull(row.Retirement);
        Assert.Empty(row.Choices);
    }

    [Fact]
    public void Only_confirmed_current_configured_nonretiring_choices_are_offered() {
        var inventory = new ProviderInventory(ProviderInventoryStatus.Complete, [
            new("gpt-6-luna"), new("gpt-4.1"), new("unknown"), new("other", Today)
        ], DateTimeOffset.UnixEpoch);
        var row = ModelReviewPolicy.Evaluate(Reference, Profile, inventory, Rules, Today);
        Assert.Equal(ModelCheck.Missing, row.Check);
        Assert.Equal("gpt-6-luna", Assert.Single(row.Choices).Id);
        Assert.Empty(ModelReviewPolicy.Evaluate(Reference with { AgentRevision = null }, Profile, inventory, Rules, Today).Choices);
        Assert.Empty(ModelReviewPolicy.Evaluate(Reference, Profile with { Kind = ProviderKind.Ollama }, inventory, Rules, Today).Choices);
        Assert.Empty(ModelReviewPolicy.Evaluate(Reference, Profile with { IsEnabled = false }, inventory, Rules, Today).Choices);
    }

    [Theory]
    [InlineData(true, "reports no scheduled date")]
    [InlineData(false, "omitted retirement information")]
    public void Missing_and_explicitly_null_shutdown_fields_stay_distinct(bool hasDate, string text) {
        var inventory = new ProviderInventory(ProviderInventoryStatus.Complete,
            [new("gpt-6-luna", HasShutdownDate: hasDate)], DateTimeOffset.UnixEpoch);
        var row = ModelReviewPolicy.Evaluate(Reference with { Stored = "gpt-6-luna" }, Profile, inventory, Rules, Today);
        Assert.Null(row.Retirement);
        Assert.Contains(text, row.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Workflow_choices_never_apply_public_notices_to_compatible_custom_endpoints() {
        var custom = WorkflowProviderOption.FromProfile(Profile with { BaseUrl = "https://service.test/v1" }, null);
        Assert.Null(custom.ChatRetirement(Rules, Profile.DefaultModel));
        Assert.NotNull(WorkflowProviderOption.FromProfile(Profile, null).ChatRetirement(Rules, Profile.DefaultModel));
    }

    [Fact]
    public void Only_one_confirmation_is_admitted_per_snapshot() {
        using var grant = new EditingUiGrant(new(new(EditingScopeKind.Dataset, Guid.NewGuid()), EditingOwner.ProviderModelReview), "stamp", "actor");
        var review = new ModelReviewSnapshot(new("test", DateTimeOffset.UnixEpoch, [], []), grant,
            new Dictionary<ModelUseKey, ModelRepairSource>());
        Assert.True(review.TryBegin());
        Assert.False(review.TryBegin());
    }

    [Theory]
    [InlineData(ModelRepairState.Conflict)]
    [InlineData(ModelRepairState.Unconfirmed)]
    [InlineData(ModelRepairState.Rejected)]
    [InlineData(ModelRepairState.SavedWithWarning)]
    public async Task Confirmed_sequence_stops_at_first_problem_and_retains_prior_saves(ModelRepairState issue) {
        var plan = Enumerable.Range(0, 3).Select(_ => new ModelRepairIntent(Reference.Key, "new")).ToArray();
        var attempts = new List<ModelRepairIntent>();
        var result = await ModelReviewService.ApplyInOrderAsync(plan, intent => {
            attempts.Add(intent);
            return Task.FromResult(new ModelRepairResult(attempts.Count == 1 ? ModelRepairState.Saved : issue, "Verified"));
        });
        Assert.Equal(issue, result.State);
        Assert.Equal(plan.Take(2), attempts);
        Assert.Collection(result.Outcomes!,
            outcome => Assert.Equal(ModelRepairState.Saved, outcome.State),
            outcome => Assert.Equal(issue, outcome.State),
            outcome => Assert.Equal(ModelRepairState.Skipped, outcome.State));
    }

    [Fact]
    public void Confirmed_plan_cannot_repeat_agents_or_inject_unavailable_models_or_cross_provider_revisions() {
        using var grant = new EditingUiGrant(new(new(EditingScopeKind.Dataset, Guid.NewGuid()), EditingOwner.ProviderModelReview), "stamp", "actor");
        var first = Reference;
        var second = Reference;
        var revision = Guid.NewGuid();
        var inventory = new ProviderInventory(ProviderInventoryStatus.Complete, [new("gpt-6-luna")], DateTimeOffset.UnixEpoch);
        var uses = new[] { first, second }.Select(item => ModelReviewPolicy.Evaluate(item, Profile, inventory, Rules, Today)).ToArray();
        var sources = new Dictionary<ModelUseKey, ModelRepairSource> {
            [first.Key] = new(first, revision, inventory),
            [second.Key] = new(second, revision, inventory)
        };
        var original = new ModelReviewSnapshot(new("test", DateTimeOffset.UnixEpoch, uses, []), grant, sources);
        var firstChoice = new ModelRepairIntent(first.Key, "gpt-6-luna");
        var secondChoice = new ModelRepairIntent(second.Key, "gpt-6-luna");
        Assert.True(ModelReviewService.EligibleSelection(original, [firstChoice, secondChoice]));
        Assert.False(ModelReviewService.EligibleSelection(original, [firstChoice, firstChoice]));
        Assert.False(ModelReviewService.EligibleSelection(original, [firstChoice with { Model = "other" }]));
        sources[second.Key] = new(second, Guid.NewGuid(), inventory);
        Assert.False(ModelReviewService.EligibleSelection(original, [firstChoice, secondChoice]));
    }
}
