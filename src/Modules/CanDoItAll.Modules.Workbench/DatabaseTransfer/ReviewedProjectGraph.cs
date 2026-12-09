using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Workbench;

public sealed record ReviewedProjectGraph(int Nodes, int Links, int Attachments, int Assignments);

public static class ProjectSubmissionGraph {
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false, MaxDepth = 16
    };

    internal static async Task<ReviewedProjectGraph> InspectAsync(byte[] archive, SharedSubmissionManifest manifest, CancellationToken token) {
        var bytes = await SharedSubmissionArchive.ReadReviewedEntryAsync(archive, PersonalProjectSubmission.DefinitionPath, token);
        ProjectSubmissionDefinition? graph;
        try {
            graph = JsonSerializer.Deserialize<ProjectSubmissionDefinition>(bytes, Format);
        } catch (JsonException error) {
            throw new InvalidDataException("The project definition could not be read.", error);
        }
        return Validate(manifest, graph);
    }

    public static ReviewedProjectGraph Validate(SharedSubmissionManifest manifest, ProjectSubmissionDefinition? graph) {
        if (graph is not { Scalars: { } scalars, Phases: { } phases, Options: { } options, Nodes: { } nodes, Links: { } links } ||
                manifest.Kind != SharedSubmissionKind.Project || graph.SourceLifetime == Guid.Empty || scalars.Name != manifest.Name ||
                !Enum.IsDefined(scalars.Status) || phases.Any(phase => phase is null || phase.Id == Guid.Empty || !Enum.IsDefined(phase.Status)) ||
                phases.DistinctBy(phase => phase.Id).Count() != phases.Count ||
                options.Any(option => option is null || option.Id == Guid.Empty || !Enum.IsDefined(option.Category)) ||
                options.DistinctBy(option => option.Id).Count() != options.Count ||
                nodes.Count > PersonalProjectSubmission.MaximumNodes || links.Count > PersonalProjectSubmission.MaximumLinks) {
            throw new InvalidDataException("The project identity, definition or graph size is invalid.");
        }
        var byKey = new Dictionary<string, ProjectSubmissionNode>(StringComparer.Ordinal);
        foreach (var node in nodes) {
            if (node is null || string.IsNullOrWhiteSpace(node.Key) || node.Key.Length > 160 || node.Key.Any(char.IsControl) ||
                    !PersonalProjectSubmission.BasicTypes.Contains(node.Type) || !double.IsFinite(node.X) || !double.IsFinite(node.Y) ||
                    !byKey.TryAdd(node.Key, node)) {
                throw new InvalidDataException("The project has an unknown, invalid or duplicate node.");
            }
        }
        foreach (var node in nodes) {
            var current = node;
            var depth = 0;
            while (current.Parent is { Length: > 0 } parent) {
                if (++depth >= nodes.Count || !byKey.TryGetValue(parent, out current)) {
                    throw new InvalidDataException("A parent is missing or the project contains a parent cycle.");
                }
            }
        }
        if (links.Any(link => link is null || string.IsNullOrEmpty(link.Source) || string.IsNullOrEmpty(link.Target) ||
                !byKey.ContainsKey(link.Source) || !byKey.ContainsKey(link.Target) || !Enum.IsDefined(link.Kind)) ||
                links.Distinct().Count() != links.Count) {
            throw new InvalidDataException("A project link is invalid, repeated or points outside the submitted graph.");
        }
        var bound = new HashSet<string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.Ordinal) { PersonalProjectSubmission.DefinitionPath };
        foreach (var file in graph.Attachments ?? []) {
            if (file is null || string.IsNullOrEmpty(file.NodeKey) || !byKey.ContainsKey(file.NodeKey) || !bound.Add(file.NodeKey) ||
                    file.Path is null || !file.Path.StartsWith("assets/", StringComparison.Ordinal) || !paths.Add(file.Path)) {
                throw new InvalidDataException("An attachment has an unknown node or an invalid or duplicate file binding.");
            }
        }
        if (bound.Count > 32 || nodes.Any(node => node.Type is ProjectObjectType.File or ProjectObjectType.ImageAsset or ProjectObjectType.VideoAsset &&
                !bound.Contains(node.Key)) || !paths.SetEquals(manifest.Files.Select(file => file.Path))) {
            throw new InvalidDataException("The project file inventory differs from its node bindings.");
        }
        var assignments = graph.Assignments ?? [];
        if (assignments.Count > PersonalProjectSubmission.MaximumNodes || assignments.Any(row => row is null || string.IsNullOrEmpty(row.NodeKey) ||
                !byKey.TryGetValue(row.NodeKey, out var task) || task.Type != ProjectObjectType.WorkItem || task.Subtype != ProjectObjectSubtypePolicy.Task) ||
                !assignments.Select(row => row.PersonId).ToHashSet().SetEquals((manifest.People ?? []).Select(person => person.Id))) {
            throw new InvalidDataException("The proposed people and their assignments do not match the submitted tasks.");
        }
        return new(nodes.Count, links.Count, bound.Count, assignments.Count);
    }
}
