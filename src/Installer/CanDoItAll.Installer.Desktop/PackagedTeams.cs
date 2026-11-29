using System.Text.Json;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Ui;

namespace CanDoItAll.Installer.Desktop;

internal static class PackagedTeams {
    private sealed record Pack(TeamEntry[] Teams);
    private sealed record TeamEntry(string Key, string RelativePath);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static IReadOnlyList<StarterTeam> Read() {
        var root = InstallationFiles.Below(AppContext.BaseDirectory, "payload/Templates/Agents");
        var pack = Read<Pack>(InstallationFiles.Below(root, "manifest.json"));
        var result = new List<StarterTeam>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in pack.Teams) {
            var details = Read<StarterTeam>(InstallationFiles.Below(root, entry.RelativePath + "/team.json"));
            if (string.IsNullOrWhiteSpace(entry.Key) || details.Key != entry.Key ||
                    string.IsNullOrWhiteSpace(details.Name) || !keys.Add(entry.Key)) {
                throw new InvalidDataException("The packaged starter-team catalog has conflicting identities.");
            }
            result.Add(details);
        }
        return result;
    }

    private static T Read<T>(string file) {
        using var input = File.OpenRead(file);
        if (input.Length > 2 * 1024 * 1024) {
            throw new InvalidDataException("The packaged starter-team metadata is too large.");
        }
        return JsonSerializer.Deserialize<T>(input, Json) ?? throw new InvalidDataException("The team metadata is empty.");
    }
}
