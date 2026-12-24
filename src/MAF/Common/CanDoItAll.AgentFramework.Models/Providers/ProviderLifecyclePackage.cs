using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CanDoItAll.AgentFramework.Models;

public sealed class ProviderLifecyclePackage {
    private sealed record Entry(AgentProviderOperationKind[] Operations, string[] Models, DateOnly Shutdown,
        string? Replacement, string Description);
    private sealed record Document(int Schema, string Authority, long Revision, DateOnly VerifiedOn, DateOnly ValidThrough,
        string Source, Entry[] Rules);
    private static readonly JsonSerializerOptions Options = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter<AgentProviderOperationKind>(allowIntegerValues: false) }
    };
    private readonly Dictionary<(AgentProviderOperationKind Operation, string Id), ModelRetirement> rules = new();
    public static ProviderLifecyclePackage Bundled { get; } = LoadBundled();
    public long Revision { get; }
    public DateOnly VerifiedOn { get; }
    public DateOnly ValidThrough { get; }
    public string Source { get; }

    private ProviderLifecyclePackage(Document document) {
        if (document.Schema != 1 || document.Authority != "OpenAI" || document.Revision <= 0 ||
            document.VerifiedOn == default || document.ValidThrough < document.VerifiedOn ||
            !Uri.TryCreate(document.Source, UriKind.Absolute, out var source) || source.Scheme != Uri.UriSchemeHttps ||
            !source.IsDefaultPort || source.UserInfo != "" || source.Host != "developers.openai.com" ||
            document.Rules.Length is 0 or > 4096) {
            throw new JsonException("Unsupported lifecycle package.");
        }
        Revision = document.Revision;
        VerifiedOn = document.VerifiedOn;
        ValidThrough = document.ValidThrough;
        Source = document.Source;
        foreach (var rule in document.Rules) {
            if (rule is null || rule.Models.Length is 0 or > 256 || rule.Operations.Length is 0 or > 16 ||
                rule.Shutdown == default || rule.Description.Length is 0 or > 1024 || rule.Description.Any(char.IsControl) ||
                rule.Replacement != null && !Valid(rule.Replacement)) {
                throw new JsonException("Invalid model retirement rule.");
            }
            foreach (var operation in rule.Operations) {
                foreach (var id in rule.Models) {
                    if (!Enum.IsDefined(operation) || !Valid(id) || rules.Count >= 16384 ||
                        !rules.TryAdd((operation, id), new(rule.Shutdown, rule.Replacement, rule.Description))) {
                        throw new JsonException("Invalid or conflicting lifecycle mapping.");
                    }
                }
            }
        }
        foreach (var (key, value) in rules) {
            if (value.Replacement is { } next && rules.ContainsKey((key.Operation, next))) {
                throw new JsonException("A target cannot itself be scheduled for retirement.");
            }
        }
    }

    public static ProviderLifecyclePackage Read(Stream stream) =>
        new(JsonSerializer.Deserialize<Document>(stream, Options) ?? throw new JsonException());

    private static ProviderLifecyclePackage LoadBundled() {
        using var data = typeof(ProviderLifecyclePackage).Assembly.GetManifestResourceStream("CanDoItAll.ProviderLifecycle.json")
            ?? throw new InvalidOperationException("Missing bundled model lifecycle data.");
        return Read(data);
    }

    private static bool Valid(string? id) => id is { Length: > 0 and <= 256 } &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':' or '/');

    internal ModelRetirement? Lookup(AgentProviderOperationKind operation, string? id) =>
        id is not null ? rules.GetValueOrDefault((operation, id)) : null;

    public ProviderLifecycleSnapshot Capture(DateOnly today, string? error = null) {
        var expired = today > ValidThrough;
        ModelRetirement? Find(AgentProviderOperationKind operation, string? model) {
            var match = Lookup(operation, model);
            return match is not null && expired ? match with { Replacement = null } : match;
        }
        return new(Revision.ToString(CultureInfo.InvariantCulture), (provider, operation, model) =>
            ProviderLifecycleRules.IsPublicOpenAi(provider) ? Find(operation, model) : null) {
            FindPublic = Find,
            ConfigurationError = expired ? "Lifecycle information has expired. Refresh the catalog before choosing replacements." : error
        };
    }
}
