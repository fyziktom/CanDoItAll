using Microsoft.UI.Dispatching;
using Velopack;

namespace CanDoItAll.Installer.Desktop.WinUI;

internal static class Program {
    [STAThread]
    private static void Main() {
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.UI.Xaml.Application.Start(initialization => {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }
}
