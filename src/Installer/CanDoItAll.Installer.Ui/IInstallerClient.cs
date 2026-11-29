using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Ui;

public sealed record StarterTeam(string Key, string Name, string Description);

public interface IInstallerClient {
    string LastInstanceRoot { get; }
    void RememberInstance(string instanceRoot);
    Task<string?> ChooseFolderAsync();
    IReadOnlyList<StarterTeam> ReadStarterTeams();
    Task<InstallerReply> SendAsync(InstallerRequest request);
    Task OpenApplicationAsync(Uri applicationUrl);
}
