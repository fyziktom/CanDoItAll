namespace CanDoItAll.Installer.Windows;

public enum PostgresBackend {
    Native,
    Docker,
    External
}

public sealed record PostgresSettings(PostgresBackend Backend, int Port = 55432, bool AllowExternalSchemaChanges = false);

public sealed record PostgresIdentity(PostgresBackend Backend, string Host, int Port, string Database, string Username,
    string SystemIdentifier, uint DatabaseOid, int MajorVersion, string ResourceIdentity);
