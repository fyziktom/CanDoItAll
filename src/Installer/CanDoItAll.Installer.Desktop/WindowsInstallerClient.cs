using System.Diagnostics;
using System.Text.Json;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Ui;

namespace CanDoItAll.Installer.Desktop;

internal sealed class WindowsInstallerClient : IInstallerClient {
    private const string RootPreference = "Installer.InstanceRoot";
    internal static string RecoveryExecutable => Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "recovery", "CanDoItAll.Installer.Cli.exe"));

    public string LastInstanceRoot => Preferences.Default.Get(RootPreference, Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CanDoItAll", "Instances", "default"));

    public void RememberInstance(string instanceRoot) => Preferences.Default.Set(RootPreference, instanceRoot);

    public IReadOnlyList<StarterTeam> ReadStarterTeams() => PackagedTeams.Read();

    public async Task<string?> ChooseFolderAsync() {
        var window = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window
            ?? throw new InvalidOperationException("No active manager window is available.");
        var picker = new global::Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
        return (await picker.PickSingleFolderAsync())?.Path;
    }

    public async Task<InstallerReply> SendAsync(InstallerRequest request) {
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
        start.ArgumentList.Add(request.Action switch {
            InstallerAction.Inspect => "status",
            InstallerAction.Plan => "plan",
            _ => "execute"
        });

        using var process = Process.Start(start) ?? throw new InvalidOperationException("The recovery worker could not start.");
        var diagnosticDrain = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        var response = ReadReplyAsync(process.StandardOutput);
        try {
            await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream, request, InstallerJson.Options);
            await process.StandardInput.BaseStream.FlushAsync();
        } finally {
            process.StandardInput.Close();
        }
        await process.WaitForExitAsync();
        await diagnosticDrain;
        var reply = await response;
        if (reply.Version != 1 || (request.Action != InstallerAction.Inspect && reply.OperationId is { } id && id != request.OperationId)) {
            throw new InvalidOperationException("The recovery worker returned an incompatible operation identity.");
        }
        return reply;
    }

    private static async Task<InstallerReply> ReadReplyAsync(StreamReader reader) {
        string? last = null;
        while (await reader.ReadLineAsync() is { } line) {
            if (!string.IsNullOrWhiteSpace(line)) {
                last = line;
            }
        }
        if (last is null || last.Length > 64 * 1024) {
            throw new InvalidOperationException("The worker exited without a valid result. Check instance status before retrying.");
        }
        return JsonSerializer.Deserialize<InstallerReply>(last, InstallerJson.Options)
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
