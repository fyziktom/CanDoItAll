using AngleSharp.Html.Dom;
using Bunit;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.Modules.Security;
using CanDoItAll.SharedProviders.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.AgentFramework;

public sealed class SharedProviderSourceAndImportComponentTests
{
    [Fact]
    public async Task Verified_source_only_approves_the_media_service_selected_by_the_operator() {
        var source = new SharedProviderSourceSnapshot(Guid.NewGuid(), "Office", new Uri("https://media.example.test/"),
            Guid.NewGuid(), true, SharedProviderSourceNetworkPolicy.AllowPrivateNetwork, SharedProviderSourceStatus.Available,
            SharedProviderSourceInstanceId.New(), null, DateTimeOffset.UtcNow, 200, "Verified", Guid.NewGuid());
        var id = new SharedProviderPublicationId(Guid.NewGuid());
        var speech = SharedProviderRoutingModelIdCodec.Create(id, "piper").Value;
        var text = SharedProviderRoutingModelIdCodec.Create(id, "whisper").Value;
        var published = new SharedMediaPublication(id.Value, new string('a', 64), "Team speech", true,
            [new(SharedMediaOperation.TranscribeSpeech, [text], text, []),
                new(SharedMediaOperation.SynthesizeSpeech, [speech], speech, ["jirka"])],
            new() { [text] = "Whisper", [speech] = "Piper" });
        var service = new RecordingSharedProviderManagementService(
            SharedProviderPublicationPanelTests.CreateLocalState(Guid.NewGuid(), isPublished: false, isEligible: true),
            [new SharedProviderSourceManagementSnapshot(source, [])]) {
            MediaPreview = new(source.ConcurrencyToken, new(2, source.RemoteInstanceId!.Value.Value, [published]), [])
        };
        await using var harness = await ComponentTestHarness.CreateAsync(
            services => services.AddSingleton<ISharedProviderManagementService>(service));
        var cut = harness.Context.Render<SharedProviderSourcesDialog>();
        await cut.WaitForElement("[data-testid='shared-provider-source-media']").ClickAsync();
        var choices = cut.FindAll("[data-testid='shared-media-service']");
        Assert.Equal(2, choices.Count);
        Assert.Contains("Whisper", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("jirka", cut.Markup, StringComparison.Ordinal);
        Assert.Null(service.MediaApproval);
        choices[0].Change(true);
        await cut.Find("[data-testid='shared-media-apply']").ClickAsync();
        var selection = Assert.IsType<SharedMediaApproval>(service.MediaApproval);
        Assert.Equal(text, selection.DefaultModel);
        Assert.Equal(SharedMediaOperation.TranscribeSpeech, Assert.Single(selection.Enabled).Operation);
    }

    [Fact]
    public async Task Provider_empty_instance_can_add_a_shared_provider_source()
    {
        var service = new RecordingSharedProviderManagementService(
            SharedProviderPublicationPanelTests.CreateLocalState(
                Guid.NewGuid(),
                isPublished: false,
                isEligible: true));
        var secret = new SecretListItem(
            Guid.NewGuid(),
            "Remote instance JWT",
            SecretKind.ApiKey,
            "workspace",
            DateTimeOffset.UtcNow);
        await using var harness = await ComponentTestHarness.CreateAsync(
            services => services.AddSingleton<ISharedProviderManagementService>(service));

        var cut = harness.Context.Render<SharedProviderSourcesDialog>(parameters => parameters
            .Add(component => component.Secrets, [secret]));

        cut.WaitForElement("[data-testid='shared-provider-source-add']").Click();
        cut.WaitForElement("[data-testid='shared-provider-source-dialog']");

        Assert.NotNull(cut.Find("[data-testid='shared-provider-connections-dialog']"));
        Assert.Contains(secret.Name, cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Imported_profile_exposes_only_local_alias_and_enabled_intent_as_inputs()
    {
        var providerId = Guid.NewGuid();
        var import = CreateImport(providerId);
        var state = new SharedProviderProfileSharingSnapshot(
            providerId,
            SharedProviderProfileOwnership.Imported,
            Publication: null,
            Eligibility: null,
            import);
        var service = new RecordingSharedProviderManagementService(state);
        await using var harness = await ComponentTestHarness.CreateAsync(
            services => services.AddSingleton<ISharedProviderManagementService>(service));

        var cut = harness.Context.Render<SharedProviderManagementPanel>(parameters => parameters
            .Add(component => component.ProviderProfileId, providerId));

        var aliasInput = cut.WaitForElement("[data-testid='shared-provider-import-alias']");
        aliasInput.Input("Local finance model");
        await cut.Find("[data-testid='shared-provider-import-save']").ClickAsync();

        cut.WaitForAssertion(() =>
        {
            Assert.Equal("Local finance model", service.ImportedUpdate?.LocalAlias);
            Assert.DoesNotContain("providers-base-url-input", cut.Markup, StringComparison.Ordinal);
            Assert.DoesNotContain("providers-api-key-input", cut.Markup, StringComparison.Ordinal);
            Assert.Contains(import.RemoteDisplayName, cut.Markup, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Source_dialog_lists_secret_names_but_never_secret_values()
    {
        var providerId = Guid.NewGuid();
        var service = new RecordingSharedProviderManagementService(
            SharedProviderPublicationPanelTests.CreateLocalState(
                providerId,
                isPublished: false,
                isEligible: true));
        var secret = new SecretListItem(
            Guid.NewGuid(),
            "Remote instance JWT",
            SecretKind.ApiKey,
            "workspace",
            DateTimeOffset.UtcNow);
        await using var harness = await ComponentTestHarness.CreateAsync(
            services => services.AddSingleton<ISharedProviderManagementService>(service));

        var cut = harness.Context.Render<SharedProviderSourcesDialog>(parameters => parameters
            .Add(component => component.Secrets, [secret]));

        cut.WaitForElement("[data-testid='shared-provider-source-add']").Click();
        cut.WaitForElement("[data-testid='shared-provider-source-dialog']");

        Assert.Contains(secret.Name, cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("component-test-secret", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("SecretValue", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Source_list_shows_offline_state_as_unavailable_and_keeps_recovery_actions()
    {
        var providerId = Guid.NewGuid();
        var source = new SharedProviderSourceSnapshot(
            Guid.NewGuid(),
            "Office network instance",
            new Uri("http://192.168.10.12:5032/"),
            Guid.NewGuid(),
            true,
            SharedProviderSourceNetworkPolicy.AllowPrivateNetwork,
            SharedProviderSourceStatus.SourceOffline,
            RemoteInstanceId: null,
            LastCatalogETag: null,
            LastSyncAtUtc: DateTimeOffset.UtcNow.AddMinutes(-5),
            LastStatusCode: 503,
            LastStatusMessage: "The source could not be reached.",
            ConcurrencyToken: Guid.NewGuid());
        var service = new RecordingSharedProviderManagementService(
            SharedProviderPublicationPanelTests.CreateLocalState(
                providerId,
                isPublished: false,
                isEligible: true),
            [new SharedProviderSourceManagementSnapshot(source, [])]);
        await using var harness = await ComponentTestHarness.CreateAsync(
            services => services.AddSingleton<ISharedProviderManagementService>(service));

        var cut = harness.Context.Render<SharedProviderSourcesDialog>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("source offline", cut.Markup, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("The source could not be reached.", cut.Markup, StringComparison.Ordinal);
            Assert.NotNull(cut.Find("[data-testid='shared-provider-source-test']"));
            Assert.NotNull(cut.Find("[data-testid='shared-provider-source-discover']"));
        });
    }

    internal static SharedProviderImportedProfileSnapshot CreateImport(Guid providerId)
    {
        var publicationId = new SharedProviderPublicationId(Guid.NewGuid());
        return new SharedProviderImportedProfileSnapshot(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Central CanDoItAll",
            publicationId,
            providerId,
            "Local alias",
            true,
            "Remote provider display name",
            SharedProviderPurpose.Chat,
            SharedProviderTransport.OpenAiCompatible,
            SharedProviderRoutingModelIdCodec.Create(publicationId, "remote-model"),
            SharedProviderSelectionState.Selected,
            SharedProviderAvailabilityState.Available,
            [],
            Guid.NewGuid(),
            Guid.NewGuid());
    }
}
