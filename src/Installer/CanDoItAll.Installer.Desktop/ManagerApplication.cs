using CanDoItAll.Installer.Ui;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Web.WebView2.Core;

namespace CanDoItAll.Installer.Desktop;

internal sealed class ManagerApplication : Application {
    protected override Window CreateWindow(IActivationState? activationState) {
        var page = new ContentPage { Title = "CanDoItAll Instance Manager" };
        StartupViewProbe.Starting();
        try {
            var runtime = CoreWebView2Environment.GetAvailableBrowserVersionString();
            if (string.IsNullOrWhiteSpace(runtime)) {
                throw new FileNotFoundException("The WebView2 runtime is missing.");
            }
            var web = new BlazorWebView { HostPage = "wwwroot/index.html" };
            StartupViewProbe.ObserveWeb(web, runtime);
            web.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(InstallerWizard) });
            web.BlazorWebViewInitializing += (_, args) => args.UserDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CanDoItAll", "Installer", "WebView2");
            web.UrlLoading += (_, args) => {
                if (args.UrlLoadingStrategy != UrlLoadingStrategy.OpenInWebView || args.Url.Scheme != Uri.UriSchemeHttps ||
                        !args.Url.IsDefaultPort || args.Url.UserInfo.Length != 0) {
                    args.UrlLoadingStrategy = UrlLoadingStrategy.CancelLoad;
                }
            };
            page.Content = web;
        } catch (Exception ex) when (ex is FileNotFoundException or DllNotFoundException ||
                ex.HResult is unchecked((int)0x80070002) or unchecked((int)0x80070003) or unchecked((int)0x80040154)) {
            var heading = new Label { Text = "WebView2 Runtime required", FontSize = 28 };
            var recovery = new Label { Text = WindowsInstallerClient.RecoveryExecutable };
            StartupViewProbe.ObserveNative(page, heading, recovery);
            page.Content = new VerticalStackLayout {
                Padding = 32,
                Spacing = 12,
                Children = {
                    heading,
                    new Label { Text = "Install Microsoft Edge WebView2 Evergreen Runtime to use the wizard. Your instance and any pending operation can be inspected with the independent recovery executable." },
                    recovery
                }
            };
        }
        return new Window(page) { Title = page.Title, Width = 1040, Height = 800 };
    }
}
