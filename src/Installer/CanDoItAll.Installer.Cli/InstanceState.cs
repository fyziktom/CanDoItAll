using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Windows;

namespace CanDoItAll.Installer.Cli;

internal sealed record InstanceIdentity(int Version, Guid Id, string OwnerSid, string Root, string Name, string DataRoot,
    int WebPort, PostgresSettings Postgres, string? LegacyRoot, string? IpfsEndpoint, LocalIpfsOptions? LocalIpfs = null);

internal sealed record Selection(string Release, string Slot, string ManifestHash, PostgresIdentity Database,
    Guid ProfileId, string ProfileFingerprint, Guid? DatasetNamespace, bool Removed = false, bool RequireApiAccess = false);


internal sealed record Operation(int Version, Guid Id, InstallerAction Action, Phase Phase, Selection? Previous,
    string? TargetRelease = null, string? TargetSlot = null, string? ManifestHash = null, PostgresIdentity? Database = null,
    string? Checkpoint = null, Guid? ProfileId = null, string? ProfileFingerprint = null, Guid? DatasetNamespace = null,
    bool WasRunning = false, string? RestoreSource = null, bool RecoverPrevious = false, PostgresIdentity? ReviewedExternal = null,
    Guid? RecoveryId = null, bool PreviousRestored = false, bool PreviousReactivated = false, bool RequireApiAccess = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PortableFingerprint = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid[]? RemovalGenerations = null) {
    public bool CanRecoverPrevious() => Action != InstallerAction.Purge && Phase < Phase.WritesEnabled && (Previous is not null ?
        Action == InstallerAction.ExportPortable || Phase < Phase.CheckpointReady || Checkpoint is not null || IsExternalApplicationUpdate() : Action == InstallerAction.Adopt && Phase < Phase.CheckpointReady);
    public bool IsExternalApplicationUpdate() => Action == InstallerAction.Update && Previous?.Database.Backend == PostgresBackend.External;
}

internal sealed record Admission(Guid InstanceId, string Release, bool WritesEnabled);
internal sealed record ReleaseBinding(Guid InstanceId, string Release, string AdmissionFile);

[SupportedOSPlatform("windows")]
internal sealed class InstanceState {
    public string Root { get; }
    public string State => Path.Combine(Root, "state");
    public string AdmissionPath => Path.Combine(State, "admission.json");
    public string SelectionPath => Path.Combine(State, "selection.json");
    public string OperationPath => Path.Combine(State, "operation.json");
    public string IdentityPath => Path.Combine(Root, "instance.json");
    public string Releases => Path.Combine(Root, "releases");
    public string Checkpoints => Path.Combine(Root, "checkpoints");
    public string JournalLock => Path.Combine(State, "operation.lock");
    public string HostLock => AdmissionPath + ".host";

    public InstanceState(string root) => Root = InstallationFiles.Physical(root);

    public static string OwnerSid => WindowsIdentity.GetCurrent().User!.Value;

    public static void SecureDirectory(string path, bool fresh) {
        var dir = new DirectoryInfo(InstallationFiles.Physical(path));
        using var identity = WindowsIdentity.GetCurrent();
        var owner = identity.User ?? throw new InvalidOperationException("A Windows user identity is required.");
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var security = new DirectorySecurity();
        security.SetOwner(owner);
        security.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { owner, system }) {
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }
        if (!dir.Exists) {
            FileSystemAclExtensions.Create(dir, security);
        } else if (fresh && !dir.EnumerateFileSystemInfos().Any()) {
            if (!owner.Equals(dir.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)))) {
                throw new InvalidOperationException("The existing directory belongs to another Windows owner.");
            }
            dir.SetAccessControl(security);
        }
        CheckOwner(dir, owner, system);
    }

    private static void CheckOwner(DirectoryInfo dir, SecurityIdentifier owner, SecurityIdentifier system) {
        var current = dir.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        if (!owner.Equals(current.GetOwner(typeof(SecurityIdentifier))) || !current.AreAccessRulesProtected ||
            current.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Any(rule => rule.AccessControlType == AccessControlType.Allow &&
                    !owner.Equals(rule.IdentityReference) && !system.Equals(rule.IdentityReference))) {
            throw new InvalidOperationException("The directory must be private to the current Windows user.");
        }
    }

    public void PrepareRoot() {
        SecureDirectory(Root, true);
        if (!File.Exists(IdentityPath) && Directory.EnumerateFileSystemEntries(Root)
                .Any(path => Path.GetFileName(path) != "state")) {
            throw new InvalidOperationException("A new instance requires an empty dedicated directory.");
        }
        SecureDirectory(State, true);
    }

    public InstanceIdentity ReadIdentity() {
        if (!Directory.Exists(Root) || !Directory.Exists(State)) {
            throw new InvalidDataException("The instance identity or lifecycle state directory is missing.");
        }
        SecureDirectory(Root, false);
        var value = InstallationFiles.Read<InstanceIdentity>(IdentityPath);
        if (value.Version != 1 || value.Id == Guid.Empty || value.OwnerSid != OwnerSid ||
                !string.Equals(value.Root, Root, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException("Instance identity, location or Windows owner does not match.");
        }
        SecureDirectory(State, false);
        return value;
    }

    public FileStream Lock(string path) {
        try {
            return new(InstallationFiles.Physical(path), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        } catch (IOException ex) {
            throw new InvalidOperationException("The instance has another active writer. Inspect its status and retry.", ex);
        }
    }

    public Selection? ReadSelection() => File.Exists(SelectionPath) ? InstallationFiles.Read<Selection>(SelectionPath) : null;
    public Operation? ReadOperation() => File.Exists(OperationPath) ? InstallationFiles.Read<Operation>(OperationPath) : null;
    public string SlotPath(string slot) => InstallationFiles.Below(Releases, ReleaseStore.Identifier(slot));
    public string Executable(string slot) => InstallationFiles.Below(SlotPath(slot), "payload/CanDoItAll.Web.exe");
    public InstanceShellOptions ShellOptions() {
        var path = InstallationFiles.Physical(Path.Combine(State, "shell.json"));
        return File.Exists(path) ? InstallationFiles.Read<InstanceShellOptions>(path) : new();
    }

    public void SaveShell(InstanceShellOptions options) =>
        InstallationFiles.Write(Path.Combine(State, "shell.json"), options);

    public void Save(Operation job) {
        InstallationFiles.Write(OperationPath, job);
        OperationDiagnostics.Observe(this, job);
    }
    public void Gate(InstanceIdentity instance, string? release, bool open) =>
        InstallationFiles.Write(AdmissionPath, new Admission(instance.Id, release ?? "", open));

    public void SaveIntent(InstallerRequest request, Guid instance) {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(request, InstallerJson.Options);
        try {
            var protectedBytes = ProtectedData.Protect(bytes, instance.ToByteArray(), DataProtectionScope.CurrentUser);
            InstallationFiles.WriteBytes(IntentPath(request.OperationId), protectedBytes);
        } finally {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public InstallerRequest ReadIntent(Guid id, Guid instance) {
        var path = InstallationFiles.Physical(IntentPath(id));
        var data = ProtectedData.Unprotect(File.ReadAllBytes(path), instance.ToByteArray(), DataProtectionScope.CurrentUser);
        try {
            return JsonSerializer.Deserialize<InstallerRequest>(data, InstallerJson.Options) ?? throw new InvalidDataException("Missing intent.");
        } finally {
            CryptographicOperations.ZeroMemory(data);
        }
    }

    public string IntentPath(Guid id) => Path.Combine(State, $"{id:N}.intent");
}
