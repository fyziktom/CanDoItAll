using System.Text.Json;
using System.Text.Json.Nodes;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Workbench;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Web.Infrastructure;

internal static class PortableProductReferences {
    private static readonly HashSet<string> PathProperties = new(StringComparer.OrdinalIgnoreCase) {
        "repositoryRoot", "workspaceRoot", "localPath", "externalPath", "scriptPath", "projectPath", "folderPath", "targetRoot", "workingDirectory"
    };

    internal static async Task ValidateOrRebindAsync(AppDbContext db, string sourceRoot, string? targetRoot, CancellationToken ct) {
        // These encrypted capability grants authorize a specific physical host location. They cannot travel with the product keyring.
        await db.Database.ExecuteSqlRawAsync("""
            DO $check$ DECLARE field record; found boolean; BEGIN
              FOR field IN SELECT table_name,column_name FROM information_schema.columns WHERE table_schema='public'
                AND data_type IN ('text','character varying','json','jsonb')
                AND (column_name ILIKE '%json%' OR column_name ILIKE '%metadata%' OR column_name ILIKE '%config%')
              LOOP
                EXECUTE format('SELECT EXISTS(SELECT FROM public.%I WHERE strpos(lower(%I::text),''"protectedroottoken"'')>0)',
                               field.table_name,field.column_name) INTO found;
                IF found THEN RAISE EXCEPTION 'External host-bound capability requires operator transfer'; END IF;
              END LOOP;
            END $check$;
            """, ct);
        var nodes = db.Set<ProjectObjectRecord>().Where(row => row.MetadataJson != "{}" && row.MetadataJson != "");
        if (targetRoot is null) {
            nodes = nodes.AsNoTracking();
        }
        await foreach (var row in nodes.AsAsyncEnumerable().WithCancellation(ct)) {
            var json = JsonNode.Parse(row.MetadataJson, documentOptions: new JsonDocumentOptions { MaxDepth = 64 }) ??
                throw new InvalidDataException("Invalid project node metadata.");
            if (Rebind(json)) {
                row.MetadataJson = json.ToJsonString();
            }
        }

        bool Rebind(JsonNode node) {
            bool changed = false;
            if (node is JsonArray array) {
                foreach (var value in array.OfType<JsonNode>()) {
                    changed |= Rebind(value);
                }
            } else if (node is JsonObject obj) {
                foreach (var (name, property) in obj.ToArray()) {
                    if (property is JsonValue scalar && PathProperties.Contains(name) &&
                        scalar.TryGetValue<string>(out string? path) && !string.IsNullOrWhiteSpace(path)) {
                        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith('/') || path.StartsWith('~')) {
                            throw new InvalidDataException("A project references a host-specific path outside managed storage.");
                        }
                        if (Path.IsPathRooted(path)) {
                            if (!Path.IsPathFullyQualified(path)) {
                                throw new InvalidDataException("A project references a drive-relative path.");
                            }
                            string full = Path.GetFullPath(path);
                            if (targetRoot is not null && InstalledProductTransfer.Within(targetRoot, full)) {
                                continue;
                            }
                            string relative = InstalledProductTransfer.Relative(sourceRoot, full);
                            if (targetRoot is not null) {
                                obj[name] = InstalledProductTransfer.Below(targetRoot, relative);
                                changed = true;
                            }
                        }
                    } else if (property is not null) {
                        changed |= Rebind(property);
                    }
                }
            }
            return changed;
        }
    }
}
