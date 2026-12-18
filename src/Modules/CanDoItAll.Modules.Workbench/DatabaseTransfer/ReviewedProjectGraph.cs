using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Workbench;

public sealed record ReviewedProjectGraph(int Nodes, int Links, int Attachments, int Assignments) {
    public string? DraftBlock { get; init; }
}

public static class ProjectSubmissionGraph {
    internal static string? GetDraftBlock(ProjectSubmissionDefinition graph) {
        if (graph.Scalars.Description is null || graph.Scalars.Objective is null || graph.Scalars.CurrentPhase is null ||
                graph.Phases.Any(item => string.IsNullOrWhiteSpace(item.Name) || item.Goal is null || item.StartDateUtc > item.EndDateUtc) ||
                graph.Options.Any(item => string.IsNullOrWhiteSpace(item.OptionName) || item.Notes is null)) {
            return "Check the project details, phases, dates and options before creating a draft.";
        }
        if (graph.Nodes.Any(node => node.Type is ProjectObjectType.ProjectRoot or ProjectObjectType.VideoAsset ||
                node.Type == ProjectObjectType.WorkItem && node.Subtype != ProjectObjectSubtypePolicy.Task ||
                node.TaskDescription is not null && node.Type != ProjectObjectType.WorkItem)) {
            return "The proposal contains a node that requires a separate binding or is not supported for draft creation.";
        }
        if (graph.Nodes.Any(node => string.IsNullOrWhiteSpace(node.Title) || node.Title.Length > 200 || node.Subtitle is null or { Length: > 240 } ||
                node.Status is null or { Length: > 120 } || node.Subtype is null or { Length: > 120 } || node.ProgressMode is null or { Length: > 32 } ||
                node.Progress is < ProjectProgressPolicy.UntrackedPercent or > 100 || node.Notes is null || node.Duration < 0 ||
                node.Start > node.End || node.Start?.Offset is { } start && start != TimeSpan.Zero || node.End?.Offset is { } end && end != TimeSpan.Zero)) {
            return "Review the node text, progress and UTC schedule before creating a draft.";
        }
        if (graph.Links.Distinct().Count() != graph.Links.Count ||
                graph.Links.Any(link => link.Kind is ProjectObjectLinkKind.Contains or ProjectObjectLinkKind.BelongsTo || link.Source == link.Target)) {
            return "Duplicate links, self-links and explicit hierarchy links cannot be imported.";
        }
        var dependencies = graph.Links.Where(link => link.Kind == ProjectObjectLinkKind.DependsOn).ToLookup(link => link.Source);
        var path = new HashSet<string>(StringComparer.Ordinal);
        var complete = new HashSet<string>(StringComparer.Ordinal);
        return graph.Nodes.Any(node => HasCycle(node.Key)) ? "The schedule contains a dependency cycle." : null;

        bool HasCycle(string key) {
            if (complete.Contains(key)) {
                return false;
            }
            if (!path.Add(key) || dependencies[key].Any(link => HasCycle(link.Target))) {
                return true;
            }
            path.Remove(key);
            complete.Add(key);
            return false;
        }
    }

    internal static IReadOnlyDictionary<string, string> Insert(WorkbenchDbContext db, ProjectSubmissionDefinition graph, Guid project,
        DateTimeOffset now, IReadOnlyDictionary<string, SavedMediaDescriptor> files) {
        var root = ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(project);
        var ids = graph.Nodes.ToDictionary(node => node.Key, _ => Guid.NewGuid(), StringComparer.Ordinal);
        var keys = ids.ToDictionary(pair => pair.Key, pair => $"{ProjectWorkbenchGraphConventions.CustomNodePrefix}{pair.Value:N}", StringComparer.Ordinal);
        foreach (var node in graph.Nodes) {
            var parent = node.Parent is { Length: > 0 } key && keys.TryGetValue(key, out var mapped) ? mapped : root;
            var destination = new ProjectObjectRecord {
                Id = ids[node.Key], ProjectId = project, NodeKey = keys[node.Key], ParentNodeKey = parent,
                ObjectType = node.Type, ObjectSubtype = node.Subtype, Title = node.Title, Subtitle = node.Subtitle,
                Notes = node.Notes, Status = node.Status, ProgressMode = node.ProgressMode, ProgressPercent = node.Progress,
                Priority = node.Priority, PositionX = node.X, PositionY = node.Y, StartUtc = node.Start,
                EndUtc = node.End, DurationSeconds = node.Duration, CreatedAtUtc = now, UpdatedAtUtc = now,
                MetadataJson = node.TaskDescription is { } description ? PersonalProjectSubmission.TaskMetadata(description) : "{}"
            };
            var media = files.GetValueOrDefault(node.Key);
            if (media is not null) {
                destination.MetadataJson = ProjectWorkbenchObjectModeling.ResolveMetadataJson(node.Type, node.Subtype, null, null, node.Notes, media);
            }
            db.Add(destination);
            var binding = ProjectNodeBindingStorage.ResolveForRuntime(destination);
            db.Add(new ProjectNodeBindingRecord {
                ProjectObjectId = destination.Id, Route = media?.Route ?? binding.Route,
                ExternalArtifactKind = media?.ArtifactKind ?? binding.ExternalArtifactKind,
                MediaRelativePath = media?.RelativePath ?? string.Empty, MediaContentType = media?.ContentType ?? string.Empty,
                MediaOriginalFileName = media?.OriginalFileName ?? string.Empty,
                StorageObjectReferenceJson = media?.StorageObjectReferenceJson ?? string.Empty,
                CreatedAtUtc = now, UpdatedAtUtc = now
            });
        }
        foreach (var link in graph.Links) {
            db.Add(new ProjectObjectLinkRecord {
                ProjectId = project, SourceNodeKey = keys[link.Source], TargetNodeKey = keys[link.Target], LinkKind = link.Kind, CreatedAtUtc = now
            });
        }
        return keys;
    }

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false, MaxDepth = 16
    };

    internal static async Task<ReviewedProjectGraph> InspectAsync(byte[] archive, SharedSubmissionManifest manifest, CancellationToken token) {
        var graph = await ReadAsync(archive, token);
        return Validate(manifest, graph);
    }

    internal static async Task<ProjectSubmissionDefinition> ReadAsync(byte[] archive, CancellationToken token) {
        var bytes = await SharedSubmissionArchive.ReadReviewedEntryAsync(archive, PersonalProjectSubmission.DefinitionPath, token);
        ProjectSubmissionDefinition? graph;
        try {
            graph = JsonSerializer.Deserialize<ProjectSubmissionDefinition>(bytes, Format);
        } catch (JsonException error) {
            throw new InvalidDataException("The project definition could not be read.", error);
        }
        return graph ?? throw new InvalidDataException("The project definition is empty.");
    }

    public static ReviewedProjectGraph Validate(SharedSubmissionManifest manifest, ProjectSubmissionDefinition? graph) {
        if (graph is not { Scalars: { } scalars, Phases: { } phases, Options: { } options, Nodes: { } nodes, Links: { } links } ||
                graph.RequestedCosts is { } window && (window.Created == default || window.Created > window.Through ||
                    window.Created.Offset != TimeSpan.Zero || window.Through.Offset != TimeSpan.Zero) ||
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
        var root = ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(manifest.SourceId);
        foreach (var node in nodes) {
            var current = node;
            var depth = 0;
            while (current.Parent is { Length: > 0 } parent) {
                if (parent == root && !byKey.ContainsKey(parent)) {
                    break;
                }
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
            if (file is null || string.IsNullOrEmpty(file.NodeKey) || !byKey.TryGetValue(file.NodeKey, out var asset) ||
                    asset.Type is not (ProjectObjectType.File or ProjectObjectType.ImageAsset or ProjectObjectType.VideoAsset) || !bound.Add(file.NodeKey) ||
                    file.Path is null || file.Path.Split('/') is not ["assets", { Length: > 0 }, { Length: > 0 }] || !paths.Add(file.Path)) {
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
                assignments.Any(row => row.Allocation is <= 0 or > 100 || row.Starts > row.Ends || !IsUtcDay(row.Starts) || !IsUtcDay(row.Ends) ||
                    row.Phase is null or { Length: > 160 }) ||
                assignments.DistinctBy(row => (row.NodeKey, row.PersonId)).Count() != assignments.Count ||
                assignments.GroupBy(row => row.NodeKey).Any(group => group.Count(item => item.IsPrimary) > 1) ||
                !assignments.Select(row => row.PersonId).ToHashSet().SetEquals((manifest.People ?? []).Select(person => person.Id))) {
            throw new InvalidDataException("The proposed people and their assignments do not match the submitted tasks.");
        }
        var unsupported = (graph.Attachments ?? []).Any(file => {
            var node = byKey[file.NodeKey];
            var name = Path.GetFileName(file.Path);
            var length = manifest.Files.Single(item => item.Path == file.Path).Length;
            return length is <= 0 or > SharedProjectAttachments.MaximumContentBytes ||
                !SharedProjectUploads.CanImport(node.Type, node.Subtype, name);
        });
        return new(nodes.Count, links.Count, bound.Count, assignments.Count) {
            DraftBlock = unsupported ? "Review only. Use supported project documents or images up to 8 MiB each. No files will be discarded."
                : assignments.Any(row => row.Phase.Length != 0) ? "Review only. Phase-specific assignments require a separate decision."
                : GetDraftBlock(graph)
        };

        static bool IsUtcDay(DateTimeOffset? value) => !value.HasValue ||
            value.Value.Offset == TimeSpan.Zero && value.Value.TimeOfDay == TimeSpan.Zero;
    }
}
