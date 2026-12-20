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
            var runtime = StartupViewProbe.CheckMissingRuntime
                ? CoreWebView2Environment.GetAvailableBrowserVersionString(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")))
                : CoreWebView2Environment.GetAvailableBrowserVersionString();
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
            page.BackgroundColor = Color.FromArgb("#061124");
            var text = Color.FromArgb("#F7F8FF");
            var heading = new Label { Text = "WebView2 Runtime required", TextColor = text, FontSize = 28 };
            var recovery = new Label { Text = WindowsInstallerClient.RecoveryExecutable, TextColor = Color.FromArgb("#4BD5EE") };
            StartupViewProbe.ObserveNative(page, heading, recovery, ex);
            page.Content = new VerticalStackLayout {
                Padding = 32,
                Spacing = 12,
                Children = {
                    new Image {
                        Source = ImageSource.FromStream(() => typeof(ManagerApplication).Assembly.GetManifestResourceStream("CanDoItAll.SetupLogo")!),
                        WidthRequest = 240, HeightRequest = 57, Aspect = Aspect.AspectFit, HorizontalOptions = LayoutOptions.Start
                    },
                    heading,
                    new Label { TextColor = text, Text = "Install Microsoft Edge WebView2 Evergreen Runtime to use the wizard. Your instance and any pending operation can be inspected with the independent recovery executable." },
                    recovery
                }
            };
        }
        return new Window(page) { Title = page.Title, Width = 1040, Height = 800 };
    }
}
