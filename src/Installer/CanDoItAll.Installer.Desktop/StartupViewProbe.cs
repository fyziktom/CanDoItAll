using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace CanDoItAll.Installer.Desktop;

internal static class StartupViewProbe {
    private enum Phase { Starting, WaitingForWebView, WebViewInitialized, WebRendered, DomTimeout, WebProbeFailed, WaitingForNativeView, NativeRendered, NativeTimeout, NativeProbeFailed }

    private const string Switch = "--verify-startup-view";
    private const string MissingRuntimeSwitch = "--verify-missing-runtime-view";
    private const string WebTitle = "CanDoItAll Instance Manager";
    private const string NativeHeading = "WebView2 Runtime required";
    private const string Query = """
        (() => ({
            title: document.title === 'CanDoItAll Instance Manager',
            fullWidth: (() => {
                const page = document.querySelector('.wizard-page');
                const body = page?.closest('main');
                return Boolean(body && body.clientWidth > 0 && page.getBoundingClientRect().width >= body.clientWidth - 2);
            })(),
            branded: [...document.querySelectorAll('.wizard-header img')].some(img =>
                img.complete && img.naturalWidth > 0 && img.getBoundingClientRect().width >= 160) &&
                getComputedStyle(document.querySelector('.wizard-header') || document.body).backgroundImage.includes('gradient'),
            heading: document.querySelector('#app h2')?.textContent.trim() === 'Choose an instance',
            folder: [...document.querySelectorAll('#app label')].some(label =>
                label.textContent.trim() === 'Instance folder' && label.querySelector('input') !== null),
            status: [...document.querySelectorAll('#app button')].some(button => button.textContent.trim() === 'Check status')
        }))()
        """;

    private static string? Mode { get; } = Console.IsOutputRedirected && Environment.GetCommandLineArgs() is [_, var mode]
        ? mode : null;
    private static bool Enabled => Mode is Switch or MissingRuntimeSwitch;
    internal static bool CheckMissingRuntime => Mode is MissingRuntimeSwitch;
    private static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);

    internal static void Starting() {
        if (Enabled) {
            Write(Phase.Starting);
        }
    }

    internal static void ObserveWeb(BlazorWebView web, string runtime) {
        if (!Enabled) {
            return;
        }
        Write(Phase.WaitingForWebView, runtime);
        web.BlazorWebViewInitialized += async (_, args) => {
            string? origin = null;
            WebDom? dom = null;
            try {
                var core = args.WebView.CoreWebView2;
                var version = core.Environment.BrowserVersionString;
                Write(Phase.WebViewInitialized, version, browserPid: core.BrowserProcessId);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(75));
                while (true) {
                    timeout.Token.ThrowIfCancellationRequested();
                    origin = SafeOrigin(core.Source);
                    if (origin != "https://0.0.0.1") {
                        await Task.Delay(250, timeout.Token);
                        continue;
                    }
                    dom = JsonSerializer.Deserialize<WebDom>(await ReadDomAsync(core).WaitAsync(timeout.Token), Json);
                    if (dom is { Title: true, Heading: true, Folder: true, Status: true, Branded: true, FullWidth: true }) {
                        Write(Phase.WebRendered, version, origin, dom, core.BrowserProcessId);
                        return;
                    }
                    await Task.Delay(250, timeout.Token);
                }
            } catch (OperationCanceledException) {
                Write(Phase.DomTimeout, runtime, origin, dom);
            } catch (Exception ex) {
                Write(Phase.WebProbeFailed, runtime, origin, dom, error: ex);
            }
        };
    }

    internal static void ObserveNative(ContentPage page, Label heading, Label recovery, Exception error) {
        if (!Enabled) {
            return;
        }
        Write(Phase.WaitingForNativeView, error: error);
        page.Loaded += async (_, _) => {
            try {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(75));
                while (true) {
                    timeout.Token.ThrowIfCancellationRequested();
                    if (heading.Handler?.PlatformView is TextBlock { IsLoaded: true, XamlRoot: not null } title &&
                            recovery.Handler?.PlatformView is TextBlock { IsLoaded: true, XamlRoot: not null } path &&
                            title.Text == NativeHeading && path.Text == WindowsInstallerClient.RecoveryExecutable) {
                        Write(Phase.NativeRendered);
                        return;
                    }
                    await Task.Delay(250, timeout.Token);
                }
            } catch (OperationCanceledException) {
                Write(Phase.NativeTimeout);
            } catch (Exception ex) {
                Write(Phase.NativeProbeFailed, error: ex);
            }
        };
    }

    private static async Task<string> ReadDomAsync(CoreWebView2 view) => await view.ExecuteScriptAsync(Query);

    private static string SafeOrigin(string? source) {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri)) {
            return "unavailable";
        }
        if (uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.Host == "0.0.0.1") {
            return "https://0.0.0.1";
        }
        return uri.Scheme == "about" ? "about" : "other";
    }

    private static void Write(Phase phase, string? runtime = null, string? origin = null, WebDom? dom = null,
            ulong? browserPid = null, Exception? error = null) {
        var window = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
        using var current = Process.GetCurrentProcess();
        var report = new {
            version = 1, phase = phase.ToString(), pid = current.Id, session = current.SessionId,
            hwnd = window is null ? 0L : WinRT.Interop.WindowNative.GetWindowHandle(window).ToInt64(),
            title = window?.Title == WebTitle ? WebTitle : null,
            runtime, origin, dom, browserPid, error = error?.GetType().Name, hresult = error?.HResult
        };
        try {
            Console.WriteLine("CanDoItAll.View " + JsonSerializer.Serialize(report, Json));
        } catch (IOException) {
            // The normal window keeps running when its diagnostic parent exits.
        }
    }

    private sealed record WebDom(bool Title, bool Heading, bool Folder, bool Status, bool Branded, bool FullWidth);
}
