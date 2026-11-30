using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Ui;

public sealed record InstallerDiagnostic(int Version, DateTimeOffset ExportedAt, Guid OperationId, InstallerAction Action,
    InstallerOutcome Outcome, PostgresMode? RequestedDatabase, OperationTrace? Trace, string ManagerVersion, string WindowsVersion);
