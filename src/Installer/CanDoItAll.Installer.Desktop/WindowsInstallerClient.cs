using System.Diagnostics;
using System.Text.Json;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Ui;

namespace CanDoItAll.Installer.Desktop;

internal sealed class WindowsInstallerClient : IInstallerClient {
    private const string RootPreference = "Installer.InstanceRoot";
    internal static string RecoveryExecutable => Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "recovery", "CanDoItAll.Installer.Cli.exe"));

    public StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;
    public string DefaultInstanceRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CanDoItAll", "Instances", "default");
    public string LastInstanceRoot => Preferences.Default.Get(RootPreference, DefaultInstanceRoot);

    public Task<DiscoveryResult> DiscoverAsync() =>
        RunWorkerAsync<DiscoveryResult>(["discover", LastInstanceRoot], null);

    public async Task<bool> SaveDiagnosticAsync(InstallerDiagnostic diagnostic) {
        var picker = new global::Windows.Storage.Pickers.FileSavePicker {
            SuggestedFileName = $"CanDoItAll-install-{diagnostic.OperationId:N}",
            SuggestedStartLocation = global::Windows.Storage.Pickers.PickerLocationId.Downloads
        };
        picker.FileTypeChoices.Add("Installation diagnostic", new List<string> { ".json" });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHandle());
        var file = await picker.PickSaveFileAsync();
        if (file is null) {
            return false;
        }
        await global::Windows.Storage.FileIO.WriteTextAsync(file, JsonSerializer.Serialize(diagnostic, InstallerJson.Options));
        return true;
    }

    public void RememberInstance(string instanceRoot) => Preferences.Default.Set(RootPreference, instanceRoot);

    public IReadOnlyList<StarterTeam> ReadStarterTeams() => PackagedTeams.Read();

    private static nint WindowHandle() {
        var window = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window
            ?? throw new InvalidOperationException("No active manager window is available.");
        return WinRT.Interop.WindowNative.GetWindowHandle(window);
    }

    public async Task<string?> ChooseFolderAsync() {
        var picker = new global::Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHandle());
        return (await picker.PickSingleFolderAsync())?.Path;
    }

    public async Task<string?> ChooseArchivePathAsync(ArchivePickerMode mode) {
        if (mode == ArchivePickerMode.Save) {
            return await MainThread.InvokeOnMainThreadAsync(() => ArchiveSavePicker.Choose(WindowHandle()));
        }
        var picker = new global::Windows.Storage.Pickers.FileOpenPicker();
        picker.FileTypeFilter.Add(".zip");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHandle());
        return (await picker.PickSingleFileAsync())?.Path;
    }

    public async Task<InstallerReply> SendAsync(InstallerRequest request) {
        var command = request.Action switch {
            InstallerAction.Inspect => "status", InstallerAction.Plan => "plan", _ => "execute"
        };
        var reply = await RunWorkerAsync<InstallerReply>([command], request);
        if (reply.Version != 1 || (request.Action != InstallerAction.Inspect && reply.OperationId is { } id && id != request.OperationId)) {
            throw new InvalidOperationException("The recovery worker returned an incompatible operation identity.");
        }
        return reply;
    }

    private static async Task<T> RunWorkerAsync<T>(string[] arguments, InstallerRequest? request) where T : class {
        var executable = InstallationFiles.Physical(RecoveryExecutable);
        if (!File.Exists(executable)) {
            throw new InvalidOperationException("The recovery executable is missing. Reopen the complete Windows installation package.");
        }
        var start = new ProcessStartInfo(executable) {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) {
            start.ArgumentList.Add(argument);
        }

        using var process = StartWorker();
        Process StartWorker() {
            try {
                return Process.Start(start) ?? throw new InvalidOperationException("The recovery worker could not start.");
            } catch (System.ComponentModel.Win32Exception error) {
                throw new InvalidOperationException($"Windows could not start the recovery worker (system error {error.NativeErrorCode}).", error);
            }
        }
        var diagnosticDrain = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        var response = ReadReplyAsync<T>(process.StandardOutput);
        try {
            if (request is not null) {
                await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream, request, InstallerJson.Options);
                await process.StandardInput.BaseStream.FlushAsync();
            }
        } finally {
            process.StandardInput.Close();
        }
        await process.WaitForExitAsync();
        await diagnosticDrain;
        return await response;
    }

    private static async Task<T> ReadReplyAsync<T>(StreamReader reader) where T : class {
        string? last = null;
        while (await reader.ReadLineAsync() is { } line) {
            if (!string.IsNullOrWhiteSpace(line)) {
                last = line;
            }
        }
        if (last is null || last.Length > 64 * 1024) {
            throw new InvalidOperationException("The worker exited without a valid result. Check instance status before retrying.");
        }
        return JsonSerializer.Deserialize<T>(last, InstallerJson.Options)
            ?? throw new InvalidOperationException("The recovery worker returned an empty result.");
    }

    public async Task OpenApplicationAsync(Uri applicationUrl) {
        if (applicationUrl.Scheme != Uri.UriSchemeHttp || !applicationUrl.IsLoopback || applicationUrl.UserInfo.Length != 0 ||
                applicationUrl.AbsolutePath != "/" || applicationUrl.Query.Length != 0 || applicationUrl.Fragment.Length != 0) {
            throw new InvalidOperationException("The worker did not return a local application address.");
        }
        if (!await Launcher.Default.OpenAsync(applicationUrl)) {
            throw new InvalidOperationException("Windows could not open its default browser.");
        }
    }
}
