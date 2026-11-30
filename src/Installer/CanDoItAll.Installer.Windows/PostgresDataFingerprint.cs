using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace CanDoItAll.Installer.Windows;

internal static class PostgresDataFingerprint {
    public static async Task<string> ReadAsync(NpgsqlConnection connection, CancellationToken ct) {
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        string result = await ReadAsync(connection, transaction, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    internal static async Task<string> ReadAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct) {
        await using (var configure = new NpgsqlCommand("SET TIME ZONE 'UTC'; SET DateStyle='ISO,YMD'; SET bytea_output=hex; SET extra_float_digits=3", connection)) {
            await configure.ExecuteNonQueryAsync(ct);
        }
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var identifiers = new NpgsqlCommandBuilder();
        List<(string Name, string Kind)> objects = [];
        const string tables = """
            SELECT c.relname::text,c.relkind::text FROM pg_class c
            JOIN pg_namespace n ON c.relnamespace=n.oid WHERE n.nspname='public'
            AND c.relkind IN ('r','p','S','m') ORDER BY c.relname::text COLLATE "C"
            """;
        await using (var list = new NpgsqlCommand(tables, connection, transaction))
        await using (var reader = await list.ExecuteReaderAsync(ct)) {
            while (await reader.ReadAsync(ct)) {
                objects.Add((reader.GetString(0), reader.GetString(1)));
            }
        }
        async Task AppendAsync(string sql) {
            await using var rows = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 0 };
            await using var data = await rows.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess, ct);
            while (await data.ReadAsync(ct)) {
                digest.AppendData(Encoding.UTF8.GetBytes(data.GetString(0)));
                digest.AppendData([0]);
            }
            digest.AppendData([0xff]);
        }
        await AppendAsync("""
            SELECT row_to_json(t)::text FROM (
                SELECT extname::text,extversion,pg_get_userbyid(extowner)::text AS owner
                FROM pg_extension WHERE extname='pg_trgm') t
            """);
        await AppendAsync("""
            SELECT row_to_json(t)::text FROM (
                SELECT c.relname::text,a.attname::text,a.attnum,a.attnotnull,a.attidentity::text,
                       pg_catalog.format_type(a.atttypid,a.atttypmod) AS data_type
                FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
                WHERE n.nspname='public' AND a.attnum>0 AND NOT a.attisdropped AND c.relkind IN ('r','p','v','m')
                ORDER BY c.relname::text COLLATE "C",a.attnum) t
            """);
        await AppendAsync("""
            SELECT row_to_json(t)::text FROM (
                SELECT c.relname::text AS relation,k.conname::text AS name,pg_get_constraintdef(k.oid) AS definition FROM pg_constraint k
                JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace
                WHERE n.nspname='public' AND k.contype IN ('p','u','f','c','x')
                ORDER BY c.relname::text COLLATE "C",k.conname::text COLLATE "C") t
            """);
        foreach (var (name, kind) in objects) {
            digest.AppendData(Encoding.UTF8.GetBytes(kind + name));
            digest.AppendData([0]);
            string qualified = "public." + identifiers.QuoteIdentifier(name);
            await AppendAsync(kind == "S"
                ? $"SELECT last_value::text || ':' || is_called::text FROM {qualified}"
                : $"""SELECT row_to_json(t)::text FROM ONLY {qualified} t ORDER BY row_to_json(t)::text COLLATE "C" """);
        }
        await AppendAsync("SELECT oid::text FROM pg_largeobject_metadata ORDER BY oid");
        await AppendAsync("SELECT loid::text || ':' || pageno::text || ':' || encode(data,'hex') FROM pg_largeobject ORDER BY loid,pageno");
        return Convert.ToHexString(digest.GetHashAndReset());
    }
}
