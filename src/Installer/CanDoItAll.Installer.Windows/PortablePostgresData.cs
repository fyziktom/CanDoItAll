using System.Buffers.Binary;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace CanDoItAll.Installer.Windows;

[SupportedOSPlatform("windows")]
internal static class PortablePostgresData {
    private const int ChunkSize = 65536;
    private static ReadOnlySpan<byte> Signature => "CDIPG001"u8;
    private sealed record Table(string Name, string Columns);
    private sealed record Constraint(string Table, string Name);
    private sealed record Schema(List<Table> Tables, List<string> Sequences, List<Constraint> ForeignKeys);

    internal static async Task ExportAsync(NpgsqlConnection db, ProcessStartInfo schemaDump, Stream output, CancellationToken ct) {
        var schema = await ReadSchemaAsync(db, ct);
        await output.WriteAsync(Signature.ToArray(), ct);
        await output.WriteAsync(await SchemaDigestAsync(schemaDump, ct), ct);
        await using var tx = await db.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var hash = await PostgresDataFingerprint.ReadAsync(db, tx, ct);
        await output.WriteAsync(Convert.FromHexString(hash), ct);
        foreach (var table in schema.Tables) {
            await ExportCopyAsync(db, $"COPY {table.Name} ({table.Columns}) TO STDOUT (FORMAT BINARY)", output, ct);
        }
        foreach (var sequence in schema.Sequences) {
            await using var command = new NpgsqlCommand($"SELECT last_value, is_called FROM {sequence}", db, tx);
            await using var row = await command.ExecuteReaderAsync(ct);
            await row.ReadAsync(ct);
            byte[] value = new byte[9];
            BinaryPrimitives.WriteInt64BigEndian(value, row.GetInt64(0));
            value[8] = row.GetBoolean(1) ? (byte)1 : (byte)0;
            await output.WriteAsync(value, ct);
        }
        await ExportCopyAsync(db, "COPY (SELECT oid, pg_get_userbyid(lomowner)::text FROM pg_largeobject_metadata ORDER BY oid) TO STDOUT (FORMAT BINARY)", output, ct);
        await ExportCopyAsync(db, "COPY (SELECT loid,pageno,data FROM pg_largeobject ORDER BY loid,pageno) TO STDOUT (FORMAT BINARY)", output, ct);
        await tx.CommitAsync(ct);
    }

    internal static async Task ImportAsync(NpgsqlConnection db, ProcessStartInfo schemaDump, Stream input, Guid sourceDataset, CancellationToken ct) {
        var schema = await ReadSchemaAsync(db, ct);
        byte[] header = new byte[72];
        await input.ReadExactlyAsync(header, ct);
        byte[] actualSchema = await SchemaDigestAsync(schemaDump, ct);
        if (!header.AsSpan(0, 8).SequenceEqual(Signature) ||
            !CryptographicOperations.FixedTimeEquals(header.AsSpan(8, 32), actualSchema)) {
            throw new InvalidDataException("The transfer requires the same PostgreSQL product schema on both installations.");
        }
        await using var tx = await db.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        async Task Execute(string sql) {
            await using var command = new NpgsqlCommand(sql, db, tx) { CommandTimeout = 0 };
            await command.ExecuteNonQueryAsync(ct);
        }
        // Foreign keys stay active. Temporarily defer them so mutually referencing rows can be copied in either order.
        foreach (var key in schema.ForeignKeys) {
            await Execute($"ALTER TABLE {key.Table} ALTER CONSTRAINT {key.Name} DEFERRABLE");
        }
        await Execute("SET CONSTRAINTS ALL DEFERRED");
        await Execute("TRUNCATE TABLE " + string.Join(", ", schema.Tables.Select(table => table.Name)));
        foreach (var table in schema.Tables) {
            await ImportCopyAsync(db, $"COPY {table.Name} ({table.Columns}) FROM STDIN (FORMAT BINARY)", input, ct);
        }
        await Execute("SET CONSTRAINTS ALL IMMEDIATE");
        foreach (var key in schema.ForeignKeys) {
            await Execute($"ALTER TABLE {key.Table} ALTER CONSTRAINT {key.Name} NOT DEFERRABLE");
        }
        foreach (var sequence in schema.Sequences) {
            byte[] encoded = new byte[9];
            await input.ReadExactlyAsync(encoded, ct);
            if (encoded[8] > 1) {
                throw new InvalidDataException("Invalid portable sequence value.");
            }
            string lastValue = BinaryPrimitives.ReadInt64BigEndian(encoded).ToString(CultureInfo.InvariantCulture);
            await Execute($"ALTER SEQUENCE {sequence} RESTART WITH {lastValue}");
            if (encoded[8] == 1) {
                await using var command = new NpgsqlCommand("SELECT pg_catalog.nextval($1::regclass)", db, tx);
                command.Parameters.AddWithValue(sequence);
                await command.ExecuteNonQueryAsync(ct);
            }
        }
        await Execute("""
            CREATE TEMP TABLE cdi_portable_lo(id oid PRIMARY KEY, owner_name text NOT NULL) ON COMMIT DROP;
            CREATE TEMP TABLE cdi_portable_page(id oid NOT NULL, page int NOT NULL CHECK (page >= 0), data bytea NOT NULL CHECK (octet_length(data) <= 2048), PRIMARY KEY(id,page)) ON COMMIT DROP;
            SELECT pg_catalog.lo_unlink(oid) FROM pg_largeobject_metadata;
            """);
        await ImportCopyAsync(db, "COPY pg_temp.cdi_portable_lo FROM STDIN (FORMAT BINARY)", input, ct);
        await ImportCopyAsync(db, "COPY pg_temp.cdi_portable_page FROM STDIN (FORMAT BINARY)", input, ct);
        if (await input.ReadAsync(new byte[1], ct) != 0) {
            throw new InvalidDataException("Unexpected trailing PostgreSQL transfer content.");
        }
        await Execute("""
            DO $body$ DECLARE item record; BEGIN
              FOR item IN SELECT * FROM pg_temp.cdi_portable_lo LOOP
                IF item.owner_name NOT IN (current_user, (SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname=current_database())) THEN
                  RAISE EXCEPTION 'Unsupported large object owner';
                END IF;
                PERFORM pg_catalog.lo_create(item.id);
                EXECUTE format('ALTER LARGE OBJECT %s OWNER TO %I', item.id, item.owner_name);
              END LOOP;
            END $body$;
            SELECT pg_catalog.lo_put(id, page::bigint * 2048, data) FROM pg_temp.cdi_portable_page ORDER BY id,page;
            """);
        if (await DatasetAsync(db, ct) != sourceDataset ||
            !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(await PostgresDataFingerprint.ReadAsync(db, tx, ct)), header.AsSpan(40))) {
            throw new InvalidDataException("The imported PostgreSQL data or dataset namespace does not match the complete source.");
        }
        await tx.CommitAsync(ct);
    }

    internal static async Task<Guid> DatasetAsync(NpgsqlConnection db, CancellationToken ct) {
        await using var command = new NpgsqlCommand("""SELECT "NamespaceId" FROM public."Infrastructure_DatasetLifecycle" WHERE "Id"=1 AND "State"=1""", db);
        return await command.ExecuteScalarAsync(ct) is Guid dataset && dataset != Guid.Empty
            ? dataset : throw new InvalidDataException("A verified active product dataset is required.");
    }

    private static async Task<Schema> ReadSchemaAsync(NpgsqlConnection db, CancellationToken ct) {
        await PostgresCheckpoint.CheckSupportedObjectsAsync(db, ct);
        const string sql = """
            SELECT EXISTS (SELECT FROM pg_class WHERE relnamespace='public'::regnamespace AND (relkind IN ('m','p','f') OR relispartition))
                OR EXISTS (SELECT FROM pg_inherits i JOIN pg_class c ON c.oid=i.inhrelid WHERE c.relnamespace='public'::regnamespace)
                OR EXISTS (SELECT FROM pg_largeobject_metadata WHERE lomacl IS NOT NULL OR pg_get_userbyid(lomowner) NOT IN
                    (current_user,(SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname=current_database())))
                OR EXISTS (SELECT FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid WHERE c.relnamespace='public'::regnamespace AND NOT t.tgisinternal)
                OR EXISTS (SELECT FROM pg_constraint WHERE connamespace='public'::regnamespace AND NOT convalidated);
            SELECT c.relname::text, string_agg(quote_ident(a.attname),',' ORDER BY a.attnum) FROM pg_class c
            JOIN pg_attribute a ON a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped AND a.attgenerated=''
            WHERE c.relnamespace='public'::regnamespace AND c.relkind='r' GROUP BY c.relname ORDER BY c.relname::text COLLATE "C";
            SELECT relname::text FROM pg_class WHERE relnamespace='public'::regnamespace AND relkind='S' ORDER BY relname::text COLLATE "C";
            SELECT c.relname::text,k.conname::text FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid WHERE c.relnamespace='public'::regnamespace
                AND k.contype='f' AND NOT k.condeferrable ORDER BY c.relname::text COLLATE "C",k.conname::text COLLATE "C";
            """;
        await using var command = new NpgsqlCommand(sql, db);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        if (reader.GetBoolean(0)) {
            throw new InvalidDataException("Custom triggers, inheritance, materialized views or externally owned large objects require an operator-managed transfer.");
        }
        Schema result = new([], [], []);
        using var names = new NpgsqlCommandBuilder();
        string TableName(string name) => "public." + names.QuoteIdentifier(name);
        await reader.NextResultAsync(ct);
        while (await reader.ReadAsync(ct)) {
            result.Tables.Add(new(TableName(reader.GetString(0)), reader.GetString(1)));
        }
        await reader.NextResultAsync(ct);
        while (await reader.ReadAsync(ct)) {
            result.Sequences.Add(TableName(reader.GetString(0)));
        }
        await reader.NextResultAsync(ct);
        while (await reader.ReadAsync(ct)) {
            result.ForeignKeys.Add(new(TableName(reader.GetString(0)), names.QuoteIdentifier(reader.GetString(1))));
        }
        if (result.Tables.Count == 0) {
            throw new InvalidDataException("The portable database has no product tables.");
        }
        return result;
    }

    private static async Task<byte[]> SchemaDigestAsync(ProcessStartInfo info, CancellationToken ct) {
        using var output = new SchemaBuffer();
        await PostgresTools.RunAsync(info, null, output, ct);
        output.Position = 0;
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var reader = new StreamReader(output, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
        while (await reader.ReadLineAsync(ct) is { } line) {
            if (!line.StartsWith("-- Dumped from database version ", StringComparison.Ordinal) &&
                !line.StartsWith("-- Dumped by pg_dump version ", StringComparison.Ordinal)) {
                digest.AppendData(Encoding.UTF8.GetBytes(line));
                digest.AppendData([10]);
            }
        }
        return digest.GetHashAndReset();
    }

    private sealed class SchemaBuffer : MemoryStream {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
            Length + buffer.Length <= 64 * 1024 * 1024 ? base.WriteAsync(buffer, ct) : throw new InvalidDataException("The portable schema exceeds its limit.");
    }

    private static async Task ExportCopyAsync(NpgsqlConnection db, string sql, Stream destination, CancellationToken ct) {
        await using var copy = await db.BeginRawBinaryCopyAsync(sql, ct);
        byte[] size = new byte[sizeof(int)];
        byte[] block = new byte[ChunkSize];
        int count;
        do {
            count = await copy.ReadAsync(block, ct);
            BinaryPrimitives.WriteInt32BigEndian(size, count);
            await destination.WriteAsync(size, ct);
            if (count > 0) {
                await destination.WriteAsync(block.AsMemory(0, count), ct);
            }
        } while (count > 0);
    }

    private static async Task ImportCopyAsync(NpgsqlConnection db, string sql, Stream source, CancellationToken ct) {
        await using var copy = await db.BeginRawBinaryCopyAsync(sql, ct);
        byte[] size = new byte[sizeof(int)];
        byte[] block = new byte[ChunkSize];
        while (true) {
            await source.ReadExactlyAsync(size, ct);
            int count = BinaryPrimitives.ReadInt32BigEndian(size);
            if (count == 0) {
                return;
            }
            if (count is < 0 or > ChunkSize) {
                throw new InvalidDataException("Invalid portable PostgreSQL block.");
            }
            await source.ReadExactlyAsync(block.AsMemory(0, count), ct);
            await copy.WriteAsync(block.AsMemory(0, count), ct);
        }
    }
}
