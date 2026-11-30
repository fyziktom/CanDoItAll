using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Ui;

public sealed record StarterTeam(string Key, string Name, string Description);
public enum ArchivePickerMode { Open, Save }

public interface IInstallerClient {
    StringComparer PathComparer { get; }
    string DefaultInstanceRoot { get; }
    string LastInstanceRoot { get; }
    Task<DiscoveryResult> DiscoverAsync();
    Task<bool> SaveDiagnosticAsync(InstallerDiagnostic diagnostic);
    void RememberInstance(string instanceRoot);
    Task<string?> ChooseFolderAsync();
    Task<string?> ChooseArchivePathAsync(ArchivePickerMode mode);
    IReadOnlyList<StarterTeam> ReadStarterTeams();
    Task<InstallerReply> SendAsync(InstallerRequest request);
    Task OpenApplicationAsync(Uri applicationUrl);
}
