using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Ui;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CanDoItAll.Installer.Ui.Tests;

public sealed class WizardTests {
    [Fact]
    public void Install_from_the_rendered_wizard_submits_the_reviewed_options_and_worker_token() {
        using var context = new BunitContext();
        var client = new RecordingClient();
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddSingleton<IInstallerClient>(client);
        var page = context.Render<InstallerWizard>();

        Button("Continue").Click();
        page.FindAll("label").Single(label => label.TextContent.Contains("Instance name")).QuerySelector("input")!.Change("Engineering");
        page.Find("select").Change(nameof(PostgresMode.Docker));
        Button("Continue").Click();
        page.Find("input[type=checkbox]").Change(true);
        Input("Set up an administrator for the HTTP API.").Change(true);
        Input("API administrator name").Change("operator");
        Input("API administrator password").Change("synthetic-private");
        Button("Continue").Click();
        Assert.Contains("Engineering", page.Markup);
        Assert.Contains("Docker", page.Markup);
        Assert.DoesNotContain("synthetic-private", page.Markup);
        Button("Install a new instance").Click();

        var request = Assert.Single(client.Requests, item => item.Action == InstallerAction.Install);
        Assert.Equal("Engineering", request.DisplayName);
        Assert.Equal(PostgresMode.Docker, request.DatabaseMode);
        Assert.Equal(["team-from-distribution"], request.Onboarding!.TeamKeys);
        Assert.Null(request.Onboarding.Provider);
        Assert.Equal(new ProductApiSetup("operator", false), request.Onboarding.ApiAccess);
        Assert.Equal("synthetic-private", request.ApiAdminPassword);
        Assert.Equal("reviewed-state", request.PlanToken);
        Assert.Equal(client.Requests.Single(item => item.Action == InstallerAction.Plan).OperationId, request.OperationId);

        AngleSharp.Dom.IElement Button(string text) => page.FindAll("button").Single(item => item.TextContent.Trim() == text);
        AngleSharp.Dom.IElement Input(string label) => page.FindAll("label").Single(item =>
            item.TextContent.Trim() == label).QuerySelector("input")!;
    }

    [Fact]
    public void Recovery_options_follow_the_worker_before_and_after_write_admission() {
        using var context = new BunitContext();
        var client = new RecordingClient {
            Inspection = new(InstallerOutcome.RecoveryRequired, "Adoption interrupted", Guid.NewGuid(), "Closed") { CanRollback = true }
        };
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddSingleton<IInstallerClient>(client);
        var page = context.Render<InstallerWizard>();
        Assert.Equal(["Resume", "Rollback"], Actions());

        client.Inspection = client.Inspection with { Phase = "WritesEnabled", CheckpointPath = Path.GetTempPath(), CanRollback = false };
        page.FindAll("button").Single(button => button.TextContent.Trim() == "Check status").Click();
        Assert.Equal(["Resume"], Actions());

        string[] Actions() => page.FindAll("select option").Select(option => option.GetAttribute("value")!).ToArray();
    }

    [Fact]
    public void Changing_provider_clears_credentials_and_cannot_submit_an_unobserved_model() {
        var draft = new WizardDraft { InstanceRoot = Path.GetTempPath() };
        draft.SelectProvider(ProductProviderKind.OpenAi);
        draft.ApiKey = "synthetic";
        draft.SelectProvider(ProductProviderKind.Ollama);
        Assert.Empty(draft.ApiKey);
        draft.Model = "never-discovered";
        Assert.Throws<ArgumentException>(() => draft.CreateRequest(false, Guid.NewGuid()));
        draft.SelectProvider(null);
        Assert.Null(draft.CreateRequest(false, Guid.NewGuid()).Onboarding!.Provider);
        draft.Action = InstallerAction.Configure;
        draft.IpfsEndpoint = "http://localhost:5083/";
        var changes = draft.CreateRequest(false, Guid.NewGuid());
        Assert.False(changes.Onboarding!.UpdateWorkspaceSettings);
        Assert.Equal(draft.IpfsEndpoint, changes.IpfsEndpoint);
    }

    [Fact]
    public void A_restore_requires_an_explicit_cutoff_acknowledgement_and_carries_no_onboarding_or_keys() {
        var draft = new WizardDraft {
            Action = InstallerAction.Restore,
            InstanceRoot = Path.GetTempPath(),
            CheckpointPath = Path.GetTempPath(),
            ApiKey = "synthetic",
            DatabaseMode = PostgresMode.External,
            ExternalConnectionString = "synthetic"
        };
        Assert.Throws<ArgumentException>(() => draft.CreateRequest(false, Guid.NewGuid()));
        draft.ConfirmRestore = true;
        var request = draft.CreateRequest(false, Guid.NewGuid());
        Assert.True(request.ConfirmRestore);
        Assert.Null(request.Onboarding);
        Assert.Null(request.ProviderApiKey);
        Assert.Null(request.ExternalConnectionString);
    }

    private sealed class RecordingClient : IInstallerClient {
        internal List<InstallerRequest> Requests { get; } = [];
        internal InstallerReply? Inspection { get; set; }
        public string LastInstanceRoot => Path.GetTempPath();
        public Task<string?> ChooseFolderAsync() => Task.FromResult<string?>(null);
        public void RememberInstance(string instanceRoot) { }
        public IReadOnlyList<StarterTeam> ReadStarterTeams() => [new("team-from-distribution", "Example team", "Seeded test definition")];
        public Task OpenApplicationAsync(Uri applicationUrl) => throw new InvalidOperationException();
        public Task<InstallerReply> SendAsync(InstallerRequest request) {
            Requests.Add(request);
            if (request.Action == InstallerAction.Inspect && Inspection is not null) {
                return Task.FromResult(Inspection);
            }
            return Task.FromResult(new InstallerReply(InstallerOutcome.Completed, "Reviewed", request.OperationId) { PlanToken = "reviewed-state" });
        }
    }
}
