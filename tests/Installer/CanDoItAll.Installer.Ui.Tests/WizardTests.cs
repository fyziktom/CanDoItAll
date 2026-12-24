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
    public async Task Discovery_shows_indeterminate_progress_on_startup_and_refresh_and_recovers_from_failure() {
        using var context = CreateContext();
        var pending = new TaskCompletionSource<DiscoveryResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new RecordingClient { Discovery = pending.Task };
        context.Services.AddSingleton<IInstallerClient>(client);
        var page = context.Render<InstallerWizard>();
        Assert.False(page.Find("progress[aria-label='Finding instances']").HasAttribute("value"));
        Assert.Empty(page.FindAll(".instance-details"));
        pending.SetResult(new([], 0, "0.5.0-beta.2"));
        await page.WaitForAssertionAsync(() => Assert.Contains("Installer 0.5.0-beta.2", page.Find("header").TextContent));
        Assert.Empty(page.FindAll("progress"));

        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Discovery = pending.Task;
        var refresh = page.FindAll("button").Single(item => item.TextContent.Trim() == "Find instances").ClickAsync(new());
        await page.WaitForAssertionAsync(() => Assert.Single(page.FindAll("progress")));
        pending.SetException(new IOException());
        await refresh;
        Assert.Empty(page.FindAll("progress"));
        Assert.Contains("Automatic discovery could not finish", page.Markup);
        Assert.NotNull(page.Find(".instance-details input"));
    }

    [Fact]
    public void Update_only_appears_for_older_managed_rows_and_requires_confirmation_of_the_exact_plan() {
        using var context = CreateContext();
        var root = Path.GetTempPath();
        var target = Path.Combine(root, "old");
        const string installed = "0.5.0-beta.2";
        const string bundled = "0.5.0-beta.10";
        var client = new RecordingClient {
            Found = new([
                new(Path.Combine(root, "current"), "Current", InstallationKind.Managed, bundled),
                new(target, "Engineering", InstallationKind.Managed, installed),
                new(Path.Combine(root, "newer"), "Newer", InstallationKind.Managed, "0.5.0"),
                new(Path.Combine(root, "removed"), "Removed", InstallationKind.Retained, installed),
                new(Path.Combine(root, "original"), "Original", InstallationKind.Legacy),
                new(Path.Combine(root, "pending"), "Pending", InstallationKind.Interrupted, installed),
                new(Path.Combine(root, "unknown"), "Unknown", InstallationKind.Managed)
            ], 0, bundled),
            InspectRoot = folder => folder == target
                ? new InstallerReply(InstallerOutcome.Completed, "Stopped", Phase: "Stopped") { InstanceName = "Engineering", InstalledVersion = installed }
                : new(InstallerOutcome.Completed, "Not installed", Phase: "Absent")
        };
        context.Services.AddSingleton<IInstallerClient>(client);
        var page = context.Render<InstallerWizard>();
        var row = page.FindAll(".instance-list li")[1];
        Assert.Contains(installed, row.TextContent);
        Assert.Contains(bundled, row.TextContent);
        Assert.Contains("Manage", row.TextContent);
        Button("Update").Click();
        var plan = Assert.Single(client.Requests, r => r.Action == InstallerAction.Plan);
        Assert.Equal(target, plan.InstanceRoot);
        Assert.Equal(InstallerAction.Update, plan.PlannedAction);
        Assert.DoesNotContain(client.Requests, r => r.Action == InstallerAction.Update);
        Assert.Contains(installed, page.Find("dl").TextContent);
        Assert.Contains(bundled, page.Find("dl").TextContent);
        Button("Update from this package").Click();
        var update = Assert.Single(client.Requests, r => r.Action == InstallerAction.Update);
        Assert.Equal(plan.OperationId, update.OperationId);
        Assert.Equal(target, update.InstanceRoot);
        Assert.Equal("reviewed-state", update.PlanToken);

        AngleSharp.Dom.IElement Button(string text) => page.FindAll("button").Single(item => item.TextContent.Trim() == text);
    }

    [Fact]
    public void Update_rechecks_the_version_before_planning_and_does_not_fall_through_to_another_action() {
        using var context = CreateContext();
        var client = new RecordingClient {
            Found = new([new(Path.GetTempPath(), "Engineering", InstallationKind.Managed, "1.0.0")], 0, "2.0.0"),
            Inspection = new(InstallerOutcome.Ready, "Running", Phase: "Running") { InstalledVersion = "1.0.0", InstanceName = "Engineering" }
        };
        context.Services.AddSingleton<IInstallerClient>(client);
        var page = context.Render<InstallerWizard>();
        Assert.Contains("Selected instance · Engineering", page.Find(".instance-details h3").TextContent);
        client.Inspection = client.Inspection with { InstalledVersion = "2.0.0" };
        page.FindAll("button").Single(item => item.TextContent.Trim() == "Update").Click();
        Assert.Contains("no longer be updated", page.Find("[role=alert]").TextContent);
        Assert.Empty(page.FindAll("option[value=Update]"));
        Assert.DoesNotContain(page.FindAll("button"), item => item.TextContent.Trim() == "Update");
        Assert.All(client.Requests, request => Assert.Equal(InstallerAction.Inspect, request.Action));
    }

    [Fact]
    public void Recovery_review_uses_the_pending_operation_identity_and_cannot_open_an_unverified_address() {
        using var context = CreateContext();
        var id = Guid.NewGuid();
        var client = new RecordingClient {
            Inspection = new(InstallerOutcome.RecoveryRequired, "Interrupted", id, "Closed")
        };
        context.Services.AddSingleton<IInstallerClient>(client);
        var page = context.Render<InstallerWizard>();
        page.FindAll("button").Single(item => item.TextContent.Trim() == "Continue").Click();
        page.FindAll("button").Single(item => item.TextContent.Trim() == "Resume interrupted maintenance").Click();
        var resume = Assert.Single(client.Requests, request => request.Action == InstallerAction.Resume);
        Assert.Equal(id, resume.OperationId);
        Assert.Null(resume.PlanToken);
        Assert.DoesNotContain("Open CanDoItAll", page.Markup);
        Assert.Equal("Back to instances", page.Find(".wizard-primary").TextContent.Trim());
    }

    [Fact]
    public void Install_from_the_rendered_wizard_submits_the_reviewed_options_and_worker_token() {
        using var context = CreateContext();
        var client = new RecordingClient();
        context.Services.AddSingleton<IInstallerClient>(client);
        var page = context.Render<InstallerWizard>();

        Button("Continue").Click();
        page.FindAll("label").Single(label => label.TextContent.Contains("Instance name")).QuerySelector("input")!.Change("Engineering");
        page.Find("select").Change(nameof(PostgresMode.Docker));
        Input("Create a desktop shortcut").Change(true);
        Input("Create a Start menu shortcut").Change(false);
        Button("Continue").Click();
        Team().Change(true);
        page.FindAll("label").Single(label => label.TextContent.Contains("API listening address"))
            .QuerySelector("select")!.Change(nameof(ProductApiAddress.AllIPv4));
        Input("Dedicated API port").Change("6059");
        Input("Set up an administrator for the HTTP API.").Change(true);
        Input("API administrator name").Change("operator");
        Input("API administrator password").Change("synthetic-private");
        Button("Continue").Click();
        Assert.NotEmpty(page.FindAll("[role=alert]"));
        Team().Change(false);
        Button("Continue").Click();
        Assert.Contains("Engineering", page.Markup);
        Assert.Contains("Docker", page.Markup);
        Assert.DoesNotContain("synthetic-private", page.Markup);
        Button("Install a new instance").Click();

        var request = Assert.Single(client.Requests, item => item.Action == InstallerAction.Install);
        Assert.Equal("Engineering", request.DisplayName);
        Assert.Equal(PostgresMode.Docker, request.DatabaseMode);
        Assert.Equal(new InstanceShellOptions(true, false, new(ProductApiAddress.AllIPv4, 6059)), request.Shell);
        Assert.Empty(request.Onboarding!.TeamKeys);
        Assert.Null(request.Onboarding.Provider);
        Assert.Equal(new ProductApiSetup("operator", false), request.Onboarding.ApiAccess);
        Assert.Equal("synthetic-private", request.ApiAdminPassword);
        Assert.Equal("reviewed-state", request.PlanToken);
        Assert.Equal(client.Requests.Single(item => item.Action == InstallerAction.Plan).OperationId, request.OperationId);

        AngleSharp.Dom.IElement Button(string text) => page.FindAll("button").Single(item => item.TextContent.Trim() == text);
        AngleSharp.Dom.IElement Team() => page.FindAll("label").Single(label => label.TextContent.Contains("Example team")).QuerySelector("input")!;
        AngleSharp.Dom.IElement Input(string label) => page.FindAll("label").Single(item =>
            item.TextContent.Trim() == label).QuerySelector("input")!;
    }

    [Fact]
    public void Recovery_options_follow_the_worker_before_and_after_write_admission() {
        using var context = CreateContext();
        var client = new RecordingClient {
            Inspection = new(InstallerOutcome.RecoveryRequired, "Adoption interrupted", Guid.NewGuid(), "Closed") { CanRollback = true }
        };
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

    [Fact]
    public void Discovery_selects_the_exact_instance_for_uninstall_and_prefills_legacy_adoption() {
        using var context = CreateContext();
        var custom = Path.Combine(Path.GetTempPath(), "custom instance");
        var original = Path.Combine(Path.GetTempPath(), "WebApp");
        var client = new RecordingClient {
            Found = new([new(custom, "Engineering", InstallationKind.Managed), new(original, "Original", InstallationKind.Legacy)], 0),
            InspectRoot = root => root == custom ? new(InstallerOutcome.Completed, "Stopped", Phase: "Stopped") :
                new(InstallerOutcome.Completed, "New instance", Phase: "Absent")
        };
        context.Services.AddSingleton<IInstallerClient>(client);
        var page = context.Render<InstallerWizard>();
        Assert.Equal(2, page.FindAll(".instance-list li").Count);
        Click("Manage");
        page.Find("select").Change(nameof(InstallerAction.Uninstall));
        Click("Continue");
        Assert.Equal(custom, client.Requests.Last().InstanceRoot);
        Assert.Equal(InstallerAction.Uninstall, client.Requests.Last().PlannedAction);
        Click("Back");
        Click("Adopt");
        Assert.Equal(original, page.FindAll("label").Single(label => label.TextContent.Trim() == "Existing script installation folder")
            .QuerySelector("input")!.GetAttribute("value"));
        Assert.DoesNotContain(original, page.FindAll("label").Single(label => label.TextContent.Trim() == "Instance folder").InnerHtml);

        void Click(string text) => page.FindAll("button").Single(button => button.TextContent.Trim() == text).Click();
    }

    [Fact]
    public async Task Confirming_installation_shows_progress_before_the_worker_finishes() {
        using var context = CreateContext();
        var worker = new TaskCompletionSource<InstallerReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new RecordingClient { InstallWorker = worker.Task };
        context.Services.AddSingleton<IInstallerClient>(client);
        var page = context.Render<InstallerWizard>();
        for (var step = 0; step < 3; step++) {
            Button("Continue").Click();
        }
        var apply = Button("Install a new instance").ClickAsync(new());
        page.WaitForAssertion(() => Assert.Single(page.FindAll("progress")));
        var id = client.Requests.Single(request => request.Action == InstallerAction.Install).OperationId;
        var trace = new OperationTrace(id, InstallerAction.Install, [new(OperationPhase.Staged, DateTimeOffset.UtcNow)]);
        client.Inspection = new(InstallerOutcome.Pending, "Worker active", id, "Staged") { Trace = trace };
        await page.WaitForAssertionAsync(() => Assert.Equal("Preparing PostgreSQL", page.Find("[role=progressbar]").GetAttribute("aria-valuetext")),
            TimeSpan.FromSeconds(8));
        worker.SetResult(new(InstallerOutcome.Ready, "Install completed.", id, "Finished", "http://127.0.0.1:5082/") {
            Trace = trace with { Steps = [.. trace.Steps, new(OperationPhase.Finished, DateTimeOffset.UtcNow)] }
        });
        await apply;
        Assert.Contains("Installation complete", page.Markup);
        Assert.Equal("Open CanDoItAll", page.Find("button.wizard-primary").TextContent.Trim());
        Assert.Contains("wizard-log", Button("Save installation log…").ClassList);
        Button("Open CanDoItAll").Click();
        Assert.Equal(new Uri("http://127.0.0.1:5082/"), client.Opened);
        Assert.Null(client.Exported);
        Button("Save installation log…").Click();
        Assert.Equal(id, client.Exported?.OperationId);

        AngleSharp.Dom.IElement Button(string text) => page.FindAll("button").Single(item => item.TextContent.Trim() == text);
    }

    [Fact]
    public async Task Reopening_an_active_operation_follows_its_journal_and_exports_only_support_fields() {
        using var context = CreateContext();
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var trace = new OperationTrace(id, InstallerAction.Install, [new(OperationPhase.Closed, now)]);
        var client = new RecordingClient {
            Inspection = new(InstallerOutcome.Pending, "synthetic-private-worker-message", id, "Closed") { Trace = trace }
        };
        context.Services.AddSingleton<IInstallerClient>(client);
        var page = context.Render<InstallerWizard>();
        page.WaitForAssertion(() => Assert.Equal("Checking and staging application files", page.Find("[role=progressbar]").GetAttribute("aria-valuetext")));
        Assert.DoesNotContain(">Closed<", page.Markup);
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next topic").Click();
        Assert.Contains("Agents and teams", page.Markup);
        var failed = trace with { Failure = new(InstallerFault.FileSystem, 32, now) };
        client.Inspection = new(InstallerOutcome.RecoveryRequired, "synthetic-private-worker-message", id, "Closed") { Trace = failed };
        await page.WaitForAssertionAsync(() => Assert.Contains("Recovery required", page.Markup), TimeSpan.FromSeconds(8));
        Assert.Equal("Save installation log…", page.Find("button.wizard-primary").TextContent.Trim());
        Assert.NotEmpty(page.FindAll("[role=alert]"));
        Assert.Empty(page.FindAll(".getting-started"));
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Save installation log…").Click();
        var report = Assert.IsType<InstallerDiagnostic>(client.Exported);
        Assert.Equal(id, report.OperationId);
        Assert.Equal(failed, report.Trace);
        Assert.DoesNotContain("synthetic-private", System.Text.Json.JsonSerializer.Serialize(report));
        Assert.DoesNotContain(client.LastInstanceRoot, System.Text.Json.JsonSerializer.Serialize(report));
        Assert.DoesNotContain(client.Requests, item => item.Action == InstallerAction.Install);
    }

    [Fact]
    public void Import_uses_the_native_picker_and_reviews_only_the_new_host_and_restored_workspace() {
        using var context = CreateContext();
        var path = Path.Combine(Path.GetTempPath(), "transport.zip");
        var client = new RecordingClient { ArchivePath = path };
        context.Services.AddSingleton<IInstallerClient>(client);
        var page = context.Render<InstallerWizard>();
        Click("Continue");
        Input("Import a portable workspace ZIP").Change(true);
        page.Find("button[aria-label='Browse for Portable workspace ZIP']").Click();
        Assert.Equal(ArchivePickerMode.Open, client.PickerMode);
        Input("Archive password").Change("archive-credential");
        Assert.True(page.Find($"option[value='{PostgresMode.External}']").HasAttribute("disabled"));
        Click("Continue");
        Assert.Contains("Review install", page.Find("h2").TextContent);
        Assert.Equal("-1", page.Find("h2").GetAttribute("tabindex"));
        Assert.DoesNotContain("archive-credential", page.Markup);
        Assert.Contains("access policy from portable workspace", page.Markup);
        var plan = Assert.Single(client.Requests, r => r.Action == InstallerAction.Plan);
        Assert.Equal(path, plan.PortablePath);
        Assert.Null(plan.Onboarding);
        Click("Back");
        Assert.Equal("Instance and storage", page.Find("h2").TextContent);
        Click("Continue");
        Click("Install a new instance");
        var request = Assert.Single(client.Requests, r => r.Action == InstallerAction.Install);
        Assert.Equal("archive-credential", request.ArchivePassword);
        Assert.Equal(path, request.PortablePath);
        Assert.Null(request.ProviderApiKey);
        Assert.Null(request.Onboarding);
        Assert.Equal("reviewed-state", request.PlanToken);

        void Click(string text) => page.FindAll("button").Single(x => x.TextContent.Trim() == text).Click();
        AngleSharp.Dom.IElement Input(string label) => page.FindAll("label").Single(x => x.TextContent.Trim() == label).QuerySelector("input")!;
    }

    [Fact]
    public void Retained_actions_export_to_the_selected_new_file_and_require_a_review_before_permanent_removal() {
        using var context = CreateContext();
        var path = Path.Combine(Path.GetTempPath(), "portable.zip");
        var client = new RecordingClient {
            ArchivePath = path,
            Inspection = new(InstallerOutcome.Completed, "Retained", Phase: "Removed") { InstanceName = "Engineering" }
        };
        context.Services.AddSingleton<IInstallerClient>(client);
        var page = context.Render<InstallerWizard>();
        Assert.Equal(["Repair", "ExportPortable", "Purge"], page.FindAll("option").Select(x => x.GetAttribute("value")));
        page.Find("select").Change(nameof(InstallerAction.ExportPortable));
        page.Find("button[aria-label='Browse for New portable ZIP']").Click();
        Assert.Equal(ArchivePickerMode.Save, client.PickerMode);
        page.Find("input[type=password]").Change("portable-password");
        Click("Continue");
        Assert.DoesNotContain("portable-password", page.Markup);
        Assert.Contains(path, page.Find("dl").TextContent);
        Click("Export retained data to a portable ZIP");
        Assert.Equal(path, page.Find("output").TextContent);
        Click("Back to instances");
        page.Find("select").Change(nameof(InstallerAction.Purge));
        Assert.Contains("Engineering", page.Markup);
        Click("Continue");
        Assert.NotEmpty(page.FindAll("[role='alert']"));
        page.Find("input[spellcheck=false]").Change("Engineering");
        client.DeclinePurge = true;
        Click("Continue");
        Assert.True(page.FindAll("button").Single(x => x.TextContent.Trim() == "Permanently delete the retained instance").HasAttribute("disabled"));
        Assert.Contains("Adopted storage", page.Markup);
        Assert.DoesNotContain(client.Requests, r => r.Action == InstallerAction.Purge);
        Click("Back");
        client.DeclinePurge = false;
        Click("Continue");
        Click("Permanently delete the retained instance");
        var deletion = Assert.Single(client.Requests, r => r.Action == InstallerAction.Purge);
        Assert.Equal("Engineering", deletion.ConfirmInstanceName);
        Assert.Equal("reviewed-state", deletion.PlanToken);
        Assert.Null(deletion.ArchivePassword);

        void Click(string text) => page.FindAll("button").Single(x => x.TextContent.Trim() == text).Click();
    }

    [Fact]
    public void Portable_validation_rejects_external_database_owned_paths_and_invalid_passwords() {
        var root = Path.Combine(Path.GetTempPath(), "instance");
        var data = Path.Combine(Path.GetTempPath(), "other-data");
        var draft = new WizardDraft { InstanceRoot = root, DataRoot = data, ImportPortable = true,
            PortablePath = Path.Combine(Path.GetTempPath(), "workspace.zip"), ArchivePassword = new string('x', 12) };
        var operation = Guid.NewGuid();
        draft.DatabaseMode = PostgresMode.External;
        Assert.Throws<ArgumentException>(() => draft.CreateRequest(true, operation));
        draft.DatabaseMode = PostgresMode.Docker;
        foreach (var folder in new[] { root, data }) {
            draft.PortablePath = Path.Combine(folder, "owned.zip");
            Assert.Throws<ArgumentException>(() => draft.CreateRequest(true, operation));
        }
        draft.PortablePath = Path.Combine(Path.GetTempPath(), "workspace.zip");
        foreach (var length in new[] { 11, 257 }) {
            draft.ArchivePassword = new string('x', length);
            Assert.Throws<InvalidDataException>(() => draft.CreateRequest(true, operation));
        }
        draft.ArchivePassword = new string(' ', 12);
        Assert.Throws<InvalidDataException>(() => draft.CreateRequest(true, operation));
        draft.ImportPortable = false;
        var request = draft.CreateRequest(true, operation);
        Assert.Null(request.ArchivePassword);
        Assert.Null(request.PortablePath);
        Assert.NotNull(request.Onboarding);
    }

    private static BunitContext CreateContext() {
        var context = new BunitContext();
        context.Services.AddCanDoItAllBaseLib();
        var navigation = context.JSInterop.SetupModule("./_content/CanDoItAll.Installer.Ui/wizard-navigation.js");
        navigation.SetupVoid("focusStep", _ => true).SetVoidResult();
        return context;
    }

    private sealed class RecordingClient : IInstallerClient {
        internal List<InstallerRequest> Requests { get; } = [];
        internal string? ArchivePath { get; init; }
        internal ArchivePickerMode? PickerMode { get; private set; }
        internal bool DeclinePurge { get; set; }
        internal InstallerReply? Inspection { get; set; }
        public DiscoveryResult Found { get; init; } = new([], 0);
        public Task<DiscoveryResult>? Discovery { get; set; }
        public Uri? Opened { get; private set; }
        public Func<string, InstallerReply>? InspectRoot { get; init; }
        public InstallerDiagnostic? Exported { get; private set; }
        public Task<InstallerReply>? InstallWorker { get; init; }
        public StringComparer PathComparer => StringComparer.Ordinal;
        public string DefaultInstanceRoot => Path.Combine(Path.GetTempPath(), "instances", "default");
        public string LastInstanceRoot => DefaultInstanceRoot;
        public Task<DiscoveryResult> DiscoverAsync() => Discovery ?? Task.FromResult(Found);
        public Task<bool> SaveDiagnosticAsync(InstallerDiagnostic diagnostic) {
            Exported = diagnostic;
            return Task.FromResult(true);
        }
        public Task<string?> ChooseFolderAsync() => Task.FromResult<string?>(null);
        public Task<string?> ChooseArchivePathAsync(ArchivePickerMode mode) {
            PickerMode = mode;
            return Task.FromResult(ArchivePath);
        }
        public void RememberInstance(string instanceRoot) { }
        public IReadOnlyList<StarterTeam> ReadStarterTeams() => [new("team-from-distribution", "Example team", "Seeded test definition")];
        public Task OpenApplicationAsync(Uri applicationUrl) {
            Opened = applicationUrl;
            return Task.CompletedTask;
        }
        public Task<InstallerReply> SendAsync(InstallerRequest request) {
            Requests.Add(request);
            if (request.PlannedAction == InstallerAction.Resume || request.Action == InstallerAction.Resume) {
                return Task.FromResult(new InstallerReply(InstallerOutcome.Completed, "Resumed", request.OperationId, ApplicationUrl: "https://example.invalid/"));
            }
            if (request.Action == InstallerAction.ExportPortable) {
                return Task.FromResult(new InstallerReply(InstallerOutcome.Completed, "Exported", request.OperationId, CheckpointPath: request.PortablePath));
            }
            if (request.PlannedAction == InstallerAction.Purge && DeclinePurge) {
                return Task.FromResult(new InstallerReply(InstallerOutcome.Refused, "Adopted storage", request.OperationId));
            }
            if (request.Action == InstallerAction.Install && InstallWorker is not null) {
                return InstallWorker;
            }
            if (request.Action == InstallerAction.Inspect && InspectRoot is not null) {
                return Task.FromResult(InspectRoot(request.InstanceRoot));
            }
            if (request.Action == InstallerAction.Inspect && Inspection is not null) {
                return Task.FromResult(Inspection);
            }
            return Task.FromResult(new InstallerReply(InstallerOutcome.Completed, "Reviewed", request.OperationId) { PlanToken = "reviewed-state" });
        }
    }
}
