using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Ui;

public sealed partial class WizardDraft {
    public bool ImportPortable { get; set; }
    public string PortablePath { get; set; } = "";
    public string ArchivePassword { get; set; } = "";
    public string ConfirmInstanceName { get; set; } = "";

    private bool UsesArchive => Action == InstallerAction.ExportPortable || (Action == InstallerAction.Install && ImportPortable);
    private string? RequestPortablePath => UsesArchive ? PortablePath.Trim() : null;
    private string? RequestArchivePassword => UsesArchive ? ArchivePassword : null;
    private string? RequestConfirmation => Action == InstallerAction.Purge ? ConfirmInstanceName : null;

    private void ValidatePortable() {
        if (Action == InstallerAction.Purge && string.IsNullOrWhiteSpace(ConfirmInstanceName)) {
            throw new ArgumentException("Type the instance name to review permanent removal.");
        }
        if (!UsesArchive) {
            return;
        }
        var path = PortablePath.Trim();
        if (!Path.IsPathFullyQualified(path) || !string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase)) {
            throw new ArgumentException("Choose the full path of a portable workspace ZIP.");
        }
        if (InstallationFiles.Within(InstanceRoot.Trim(), path) ||
                (!string.IsNullOrWhiteSpace(DataRoot) && InstallationFiles.Within(DataRoot.Trim(), path))) {
            throw new ArgumentException("Choose an archive outside the instance and data folders.");
        }
        PortableArchive.ValidatePassphrase(ArchivePassword);
        if (Action == InstallerAction.Install && DatabaseMode == PostgresMode.External) {
            throw new ArgumentException("Import requires a new, dedicated native or Docker database.");
        }
    }
}
