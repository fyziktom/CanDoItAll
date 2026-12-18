using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Builder;
using CanDoItAll.Processes.Templates;

namespace CanDoItAll.Composition;

internal static class ReviewedProcessTransfer {
    private sealed record Proposal(int Version, string Content, IReadOnlyDictionary<string, string> Subprocesses, string? LaunchDriverHash);

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) {
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false
    };

    public static async Task<byte[]> ExportAsync(ProcessAuthoringContent process, ProcessExecutableDefinitionResolver resolver, CancellationToken token) {
        var dependencies = await resolver.ReviewGlobalDependenciesAsync(process, token);
        var drivers = process.Definition.LaunchDriverActivations;
        if (dependencies.Count == 0 && drivers.Count == 0 && process.Imports.Count == 0) {
            return Encoding.UTF8.GetBytes(ProcessAuthoringCodec.Write(process));
        }
        var portable = ProcessAuthoringCodec.Read(ProcessAuthoringCodec.Write(process with { Dependencies = new Dictionary<string, ProcessExecutableDefinitionSource>() }));
        portable.Definition.LaunchDriverActivations.Clear();
        var proposal = new Proposal(1, ProcessAuthoringCodec.Write(portable), dependencies, drivers.Count == 0 ? null : Hash(drivers));
        return JsonSerializer.SerializeToUtf8Bytes(proposal, Format);
    }

    public static async Task<(ProcessAuthoringContent Content, string Bindings)> ReviewAsync(SharedApprovedDefinition candidate,
        ProcessAuthoringWorkspace workspace, ProcessExecutableDefinitionResolver resolver, CancellationToken token) {
        try {
            using var document = JsonDocument.Parse(candidate.Content, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var proposal = document.RootElement.TryGetProperty("version", out _)
                ? document.RootElement.Deserialize<Proposal>(Format) ?? throw new JsonException()
                : new Proposal(1, new UTF8Encoding(false, true).GetString(candidate.Content), new Dictionary<string, string>(), null);
            var content = ProcessAuthoringCodec.Read(proposal.Content);
            var definition = content.Definition;
            if (proposal.Version != 1 || definition.DisplayName != candidate.Manifest.Name ||
                    ProcessDefinitionCatalogProjectionService.CreateDefinitionId(new(definition.Key)).Value != candidate.Manifest.SourceId ||
                    content.RoleResources is null || content.Guidance is null || content.References is null || content.Imports is null ||
                    content.Dependencies is not { Count: 0 } || definition.LaunchDriverActivations is not { Count: 0 } || proposal.Subprocesses is null) {
                throw new TransferTicketException("The definition or its runtime bindings do not match the portable process format.");
            }
            if (proposal.LaunchDriverHash is not null) {
                var installed = workspace.ReadTemplate(definition.Key).Definition.LaunchDriverActivations;
                if (installed.Count == 0 || Hash(installed) != proposal.LaunchDriverHash) {
                    throw new TransferTicketException("The installed launch settings differ. Reconcile the template versions before creating a draft.");
                }
                definition.LaunchDriverActivations.AddRange(installed);
            }
            var resolved = await resolver.ReviewGlobalDependenciesAsync(content, token);
            if (resolved.Count != proposal.Subprocesses.Count ||
                    resolved.Any(pair => !proposal.Subprocesses.TryGetValue(pair.Key, out var hash) || pair.Value != hash)) {
                throw new TransferTicketException("The subprocess versions differ. Install or publish matching definitions before creating a draft.");
            }
            var lines = resolved.Select(pair => $"Matched subprocess · {pair.Key} · {pair.Value}")
                .Concat(definition.LaunchDriverActivations.Select(driver => $"Installed launch settings · {driver.DriverKey}"))
                .Concat(content.Imports.Select(import => $"Embedded component · {import.Component.Title} · {import.Component.SourceJsonHash}"));
            return (content, string.Join(Environment.NewLine, lines));
        } catch (TransferTicketException) {
            throw;
        } catch (Exception error) when (error is InvalidOperationException or ArgumentException or JsonException or InvalidDataException or
                NullReferenceException or NotSupportedException or KeyNotFoundException) {
            throw new TransferTicketException("The process is invalid or a required template is missing. Verify the installed versions, roles, steps and subprocesses.");
        }
    }

    private static string Hash(List<ProcessTemplateDriverActivationDocument> drivers)
        => ProcessAuthoringCodec.Hash(JsonSerializer.Serialize(drivers, Format));
}
