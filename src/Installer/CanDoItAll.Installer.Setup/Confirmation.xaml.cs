using System.Windows;

namespace CanDoItAll.Installer.Setup;

public partial class Confirmation : Window {
    private readonly Func<Action<string>, int> install;
    public int ExitCode { get; private set; }

    internal Confirmation(string installed, string release, int comparison, bool needsRepair, string root, Func<Action<string>, int> install) {
        InitializeComponent();
        this.install = install;
        Installed.Text = installed;
        Incoming.Text = release;
        Location.Text = root;
        if (comparison < 0) {
            Heading.Text = "A newer manager is already installed";
            Description.Text = "Keep your installed version. To update, download a newer installer.";
            Arrow.Visibility = Visibility.Hidden;
            Continue.Visibility = Visibility.Collapsed;
            Cancel.Content = "Close";
            ExitCode = 1;
            return;
        }
        string action = needsRepair ? "Repair" : comparison == 0 ? "Reinstall" : "Update";
        Heading.Text = $"{action} Instance Manager?";
        Description.Text = (needsRepair ? "The previous installation is incomplete. " : "") +
            "Finish any work in the manager first. Setup will replace the manager files and reopen it. " +
            "Your CanDoItAll instances and their data stay unchanged.";
        Continue.Content = $"{action} manager";
        Closing += (_, args) => args.Cancel = Progress.IsVisible;
    }

    private async void Apply(object sender, RoutedEventArgs args) {
        Actions.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Visible;
        Heading.Text = "Installing Instance Manager…";
        Description.Text = "The manager will open when setup finishes.";
        try {
            ExitCode = await Task.Run(() => install(message => Dispatcher.Invoke(() => Description.Text = message)));
        } catch (Exception error) {
            ExitCode = 1;
            MessageBox.Show(this, error.Message, "CanDoItAll setup failed", MessageBoxButton.OK, MessageBoxImage.Error);
        } finally {
            Progress.Visibility = Visibility.Collapsed;
            Close();
        }
    }
}
