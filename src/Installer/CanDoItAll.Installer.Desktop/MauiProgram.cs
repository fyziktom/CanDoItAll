using CanDoItAll.Components.BaseLib;
using CanDoItAll.Installer.Ui;

namespace CanDoItAll.Installer.Desktop;

internal static class MauiProgram {
    internal static MauiApp CreateMauiApp() {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<ManagerApplication>();
        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddCanDoItAllBaseLib();
        builder.Services.AddSingleton<IInstallerClient, WindowsInstallerClient>();
        return builder.Build();
    }
}
