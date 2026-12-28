using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;

namespace CanDoItAll.Tests.Unit.LlmChats;

public sealed class LlmChatDefinitionServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-08-14T12:00:00Z");

    [Fact]
    public void Definition_query_normalizes_and_bounds_search_text()
    {
        var query = new LlmChatDefinitionQuery(
            searchText: "  incident response  ",
            tags: [" Operations ", "INCIDENT-RESPONSE", "operations"]);

        Assert.Equal("incident response", query.SearchText);
        Assert.Equal(["incident-response", "operations"], query.Tags);
        Assert.Throws<ArgumentException>(() => new LlmChatDefinitionQuery(
            searchText: new string('x', LlmChatDefinitionQuery.MaximumSearchLength + 1)));
        Assert.Throws<ArgumentException>(() => new LlmChatDefinitionQuery(
            tags: Enumerable.Range(0, LlmChatDefinitionQuery.MaximumTagFilters + 1)
                .Select(index => $"tag-{index}")
                .ToArray()));
    }

    [Fact]
    public void Voice_selection_is_validated_and_distinguishes_create_receipts() {
        var microphone = new AgentVoiceRoute {
            IsEnabled = true, ProviderProfileId = Guid.NewGuid(), DriverKind = AgentVoiceDriverKind.OpenAiRealtime,
            Model = AgentVoiceDefaults.OpenAiLiveTranscriptionModel, Language = "cs"
        };
        var create = new CreateLlmChatDefinitionCommand("Support", "", "", "Instructions", Guid.NewGuid(), "model",
            new LlmModelSettings(), null, null, "Initial");
        LlmChatDefinitionCreateFingerprint Prepare(LlmChatVoiceSettings? voice) =>
            LlmChatDefinitionCreatePreparation.Prepare(create with { Voice = voice }).Fingerprint;

        var inherit = new LlmChatVoiceSettings(true, microphone);
        Assert.NotEqual(Prepare(null), Prepare(inherit));
        Assert.NotEqual(Prepare(inherit), Prepare(inherit with { IsEnabled = false }));
        Assert.NotEqual(Prepare(inherit), Prepare(inherit with { AutoSendRecording = false }));
        Assert.NotEqual(Prepare(inherit), Prepare(inherit with { AutoSendRecording = true }));
        Assert.NotEqual(Prepare(inherit), Prepare(inherit with { Microphone = microphone with { Language = "en" } }));
        Assert.Throws<ArgumentException>(() => Prepare(new(true)));
        Assert.Throws<ArgumentException>(() => Prepare(new(false, microphone with { IsEnabled = false })));
        Assert.Throws<ArgumentException>(() => Prepare(new(false, microphone with { Model = "" })));
        Assert.Throws<ArgumentException>(() => Prepare(new(true, microphone with { ProviderProfileId = Guid.Empty })));
        Assert.Throws<ArgumentException>(() => Prepare(new(true, microphone with { Language = "cs!" })));
    }

    [Fact]
    public void Requested_sharing_names_do_not_use_the_custom_tag_capacity_in_a_create_receipt() {
        var custom = Enumerable.Range(1, LlmChatDefinitionValidation.MaximumTags).Select(index => $"tag-{index:D2}").ToArray();
        var request = new CreateLlmChatDefinitionCommand("Support", "", "", "Instructions", Guid.NewGuid(), "model", new LlmModelSettings(),
            null, null, "Initial", ["SHARED", .. custom, " Api "]);
        var prepared = LlmChatDefinitionCreatePreparation.Prepare(request);
        Assert.Equal(["api", "shared", .. custom], prepared.Definition.Tags);
        Assert.Throws<ArgumentException>(() => LlmChatDefinitionCreatePreparation.Prepare(request with { Tags = [.. custom, "another"] }));
    }

    [Fact]
    public async Task Api_catalog_requires_its_sharing_reader_and_combines_requested_exclusions_before_paging() {
        var repo = new InMemoryLlmChatDefinitionRepository();
        var resolver = new StubLlmChatProviderResolver();
        var standalone = CreateService(repo, resolver);
        var first = await CreateDefinitionAsync(standalone);
        var second = await CreateDefinitionAsync(standalone);
        var third = await CreateDefinitionAsync(standalone);
        var query = new LlmChatDefinitionQuery(take: 1) { OnlyApiAvailable = true, UnavailableDefinitionIds = new HashSet<Guid> { first.Definition.Id.Value } };
        await Assert.ThrowsAsync<InvalidOperationException>(() => standalone.ListPageAsync(query));
        var sharing = new SharingReader(new(new HashSet<Guid> { second.Definition.Id.Value }, new HashSet<Guid> { second.Definition.Id.Value }));
        var service = new LlmChatDefinitionApplicationService(repo, repo, new InlineLlmChatUnitOfWork(), resolver, new FixedTimeProvider(Now), repo, sharingReader: sharing);
        var result = (await service.ListPageAsync(query)).Value!;
        Assert.Equal(third.Definition.Id, Assert.Single(result.Items).Definition.Id);
        Assert.Null(result.NextCursor);
        var detail = (await service.GetAsync(second.Definition.Id)).Value!;
        Assert.Equal(["shared"], detail.EffectiveTags);
        Assert.Equal([null, second.Definition.Id.Value], sharing.Requests);
    }

    private sealed class SharingReader(LlmChatSharingSnapshot sharing) : ILlmChatSharingReader {
        public List<Guid?> Requests { get; } = [];

        public Task<LlmChatSharingSnapshot> ReadAsync(Guid? definitionId, CancellationToken token) {
            Requests.Add(definitionId);
            return Task.FromResult(sharing);
        }
    }

    [Fact]
    public async Task List_page_applies_search_before_paging()
    {
        var repository = new InMemoryLlmChatDefinitionRepository();
        var service = CreateService(repository, new StubLlmChatProviderResolver());
        var providerId = Guid.NewGuid();
        await service.CreateAsync(new CreateLlmChatDefinitionCommand(
            "General assistant",
            "Handles ordinary questions",
            string.Empty,
            "Be concise.",
            providerId,
            "gpt-5",
            new LlmModelSettings(),
            null,
            null,
            "Initial",
            ["general"]));
        await service.CreateAsync(new CreateLlmChatDefinitionCommand(
            "Operations assistant",
            "Handles incidents",
            string.Empty,
            "Be precise.",
            providerId,
            "gpt-5",
            new LlmModelSettings(),
            null,
            null,
            "Initial",
            ["incident-response"]));

        var result = await service.ListPageAsync(new LlmChatDefinitionQuery(
            take: 1,
            searchText: " RESPONSE "));

        Assert.True(result.IsSuccess);
        var definition = Assert.Single(result.Value!.Items);
        Assert.Equal("Operations assistant", definition.Definition.Name);
        Assert.Null(result.Value.NextCursor);
    }

    [Fact]
    public async Task List_page_matches_all_normalized_tag_filters_before_paging()
    {
        var repository = new InMemoryLlmChatDefinitionRepository();
        var service = CreateService(repository, new StubLlmChatProviderResolver());
        var providerId = Guid.NewGuid();
        await service.CreateAsync(new CreateLlmChatDefinitionCommand(
            "General assistant",
            "Handles ordinary questions",
            string.Empty,
            "Be concise.",
            providerId,
            "gpt-5",
            new LlmModelSettings(),
            null,
            null,
            "Initial",
            ["general", "common"]));
        await service.CreateAsync(new CreateLlmChatDefinitionCommand(
            "Operations assistant",
            "Handles incidents",
            string.Empty,
            "Be precise.",
            providerId,
            "gpt-5",
            new LlmModelSettings(),
            null,
            null,
            "Initial",
            ["incident-response", "common", " SHARED "]));

        var result = await service.ListPageAsync(new LlmChatDefinitionQuery(
            take: 1,
            tags: [" COMMON ", "Incident-Response", " API "]));

        Assert.True(result.IsSuccess);
        Assert.Equal("Operations assistant", Assert.Single(result.Value!.Items).Definition.Name);
        Assert.Null(result.Value.NextCursor);
        Assert.Equal(["api", "common", "incident-response"], result.Value.Items[0].EffectiveTags);
        Assert.Empty((await service.ListPageAsync(new(tags: ["shared"]))).Value!.Items);
    }

    [Fact]
    public async Task Create_and_update_resolve_provider_and_append_an_immutable_revision()
    {
        var repository = new InMemoryLlmChatDefinitionRepository();
        var resolver = new StubLlmChatProviderResolver();
        var service = CreateService(repository, resolver);
        var providerId = Guid.NewGuid();

        var created = await service.CreateAsync(new CreateLlmChatDefinitionCommand(
            "Support assistant",
            "Answers support questions",
            "https://example.test/support.png",
            "Be concise.",
            providerId,
            "gpt-5",
            new LlmModelSettings(0.2) { ThinkingEffort = AgentReasoningEffortLevel.High },
            TimeSpan.FromMinutes(2),
            null,
            "Initial"));

        Assert.True(created.IsSuccess);
        Assert.Equal(LlmChatDefinitionStatus.Draft, created.Value!.Definition.Status);
        Assert.Equal(1, created.Value.Revision.Revision.Value);
        Assert.Equal(ProviderKind.OpenAi, created.Value.Revision.ProviderKind);
        Assert.Equal(AgentReasoningEffortLevel.High, created.Value.Revision.Settings.ThinkingEffort);

        var updated = await service.UpdateAsync(new UpdateLlmChatDefinitionCommand(
            created.Value.Definition.Id,
            "Support assistant v2",
            "Updated",
            string.Empty,
            "Use short answers.",
            providerId,
            "gpt-5",
            new LlmModelSettings(0.1) { ThinkingEffort = AgentReasoningEffortLevel.Low },
            TimeSpan.FromMinutes(1),
            null,
            "Tune",
            created.Value.Definition.ConcurrencyToken));

        Assert.True(updated.IsSuccess);
        Assert.Equal(2, updated.Value!.Revision.Revision.Value);
        Assert.Equal(2, updated.Value.Definition.CurrentRevision.Value);
        Assert.Equal("Support assistant", created.Value.Definition.Name);
        Assert.Equal("Support assistant v2", updated.Value.Definition.Name);
        Assert.Equal(2, resolver.Requests.Count);
    }

    [Fact]
    public async Task Archived_definition_is_read_only_and_cannot_be_reactivated()
    {
        var repository = new InMemoryLlmChatDefinitionRepository();
        var service = CreateService(repository, new StubLlmChatProviderResolver());
        var created = await CreateDefinitionAsync(service);
        var archived = await service.ChangeStatusAsync(new ChangeLlmChatDefinitionStatusCommand(
            created.Definition.Id,
            LlmChatDefinitionStatus.Archived,
            created.Definition.ConcurrencyToken));

        var update = await service.UpdateAsync(new UpdateLlmChatDefinitionCommand(
            created.Definition.Id,
            "Changed",
            string.Empty,
            string.Empty,
            string.Empty,
            created.Revision.ProviderProfileId,
            created.Revision.Model,
            new LlmModelSettings(),
            null,
            null,
            "Should fail",
            archived.Value!.Definition.ConcurrencyToken));
        var reactivate = await service.ChangeStatusAsync(new ChangeLlmChatDefinitionStatusCommand(
            created.Definition.Id,
            LlmChatDefinitionStatus.Active,
            archived.Value.Definition.ConcurrencyToken));

        Assert.True(update.IsFailure);
        Assert.Contains(update.Errors, error => error.Code == LlmChatErrorCodes.DefinitionNotActive);
        Assert.True(reactivate.IsFailure);
        Assert.Contains(reactivate.Errors, error => error.Code == LlmChatErrorCodes.DefinitionNotActive);
    }

    [Fact]
    public async Task Suspended_definition_can_be_reactivated_but_blocks_conversation_start()
    {
        var repository = new InMemoryLlmChatDefinitionRepository();
        var service = CreateService(repository, new StubLlmChatProviderResolver());
        var created = await CreateDefinitionAsync(service);
        var active = await service.ChangeStatusAsync(new ChangeLlmChatDefinitionStatusCommand(
            created.Definition.Id,
            LlmChatDefinitionStatus.Active,
            created.Definition.ConcurrencyToken));
        var suspended = await service.ChangeStatusAsync(new ChangeLlmChatDefinitionStatusCommand(
            created.Definition.Id,
            LlmChatDefinitionStatus.Suspended,
            active.Value!.Definition.ConcurrencyToken));
        var reactivated = await service.ChangeStatusAsync(new ChangeLlmChatDefinitionStatusCommand(
            created.Definition.Id,
            LlmChatDefinitionStatus.Active,
            suspended.Value!.Definition.ConcurrencyToken));

        Assert.True(reactivated.IsSuccess);
        Assert.Equal(LlmChatDefinitionStatus.Active, reactivated.Value!.Definition.Status);
    }

    private static LlmChatDefinitionApplicationService CreateService(
        InMemoryLlmChatDefinitionRepository repository,
        StubLlmChatProviderResolver resolver)
        => new(repository, repository, new InlineLlmChatUnitOfWork(), resolver, new FixedTimeProvider(Now), repository);

    internal static async Task<LlmChatDefinitionDetails> CreateDefinitionAsync(
        LlmChatDefinitionApplicationService service)
    {
        var result = await service.CreateAsync(new CreateLlmChatDefinitionCommand(
            "Support assistant",
            string.Empty,
            string.Empty,
            "Be concise.",
            Guid.NewGuid(),
            "gpt-5",
            new LlmModelSettings(),
            null,
            null,
            "Initial"));
        return result.Value!;
    }
}
