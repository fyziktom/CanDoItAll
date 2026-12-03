using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.FileSystem;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Processes;

internal static class ProcessStaffingFolderReadiness {
    public static ProcessStaffingFolderAccess Evaluate(AgentProcessRoleReadinessRequest step,
        IReadOnlyDictionary<string, string> variables, ProcessLaunchAgentCeiling? ceiling, IExternalTargetPathRegistryFactory? registries) {
        var grantsRunAccess = ProcessExecutionMetadataBuilder.ShouldGroundExternalTargetAliases(step.AllowedOperations, step.OperationTargetScope);
        var writesExternalArtifact = step.AllowedOperations.Contains(ProcessOperationContractNames.WriteExternalArtifactDestination, StringComparer.OrdinalIgnoreCase);
        if (!grantsRunAccess && !writesExternalArtifact) {
            return ProcessStaffingFolderAccess.NotRequested;
        }

        var aliases = ProcessExecutionMetadataBuilder.ResolveTrustedExternalTargetAliases(variables);
        if (aliases.Count == 0) {
            var hasConfiguredTarget = ProcessProductRootResolver.ResolveInspectableProductRoot(variables).Kind != ProcessProductRootResolutionKind.NotConfigured ||
                variables.Any(pair => ProcessExecutionMetadataBuilder.TrustedExternalTargetVariableNames.Contains(pair.Key) &&
                    !string.IsNullOrWhiteSpace(pair.Value));
            return writesExternalArtifact || hasConfiguredTarget ? ProcessStaffingFolderAccess.Unavailable : ProcessStaffingFolderAccess.NotRequested;
        }

        var writable = ProcessExecutionMetadataBuilder.AllowsProductMutation(step.AllowedOperations, step.OperationTargetScope);
        if (registries is null || !grantsRunAccess || writesExternalArtifact && !writable) {
            return ProcessStaffingFolderAccess.Unavailable;
        }
        var authority = ceiling is null ? null : new EffectiveExternalTargetAccessScope(ceiling.WritableExternalTargetAliases, ceiling.ReadOnlyExternalTargetAliases);
        try {
            var registry = registries.CreateForInspection(ProcessExternalTargetRootBindingResolver.Resolve(variables, aliases));
            var targets = aliases.ToHashSet(ExternalTargetAliasCodec.EqualityComparer);
            foreach (var pair in variables.Where(pair => ProcessExecutionMetadataBuilder.TrustedExternalTargetVariableNames.Contains(pair.Key) &&
                Path.IsPathFullyQualified(pair.Value))) {
                if (!registry.TryCreateAlias(pair.Value, out var target) || !aliases.Any(root => ExternalTargetAliasCodec.IsAliasWithinRoot(target, root))) {
                    return ProcessStaffingFolderAccess.Unavailable;
                }
                targets.Add(target);
            }
            bool MayUseParent(string parent) => registry.TryCreateAlias(parent, out var alias) &&
                aliases.Any(grant => ExternalTargetAliasCodec.IsAliasWithinRoot(alias, grant)) && (authority is null || authority.CanWrite(alias));
            foreach (var alias in targets) {
                if (registry.TryResolve(alias, out var path, out _) != ExternalTargetAliasResolutionKind.Resolved ||
                    (authority is not null && !(writable ? authority.CanWrite(alias) : authority.CanRead(alias))) ||
                    !DirectoryAccessProbe.CanAccess(path, writable, MayUseParent)) {
                    return ProcessStaffingFolderAccess.Unavailable;
                }
            }
        } catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            return ProcessStaffingFolderAccess.Unavailable;
        }
        return writable ? ProcessStaffingFolderAccess.Write : ProcessStaffingFolderAccess.Read;
    }

    public static ProcessStaffingFolderAccess ForAgent(ProcessStaffingFolderAccess access, AgentDefinition agent) {
        if (access is not (ProcessStaffingFolderAccess.Read or ProcessStaffingFolderAccess.Write)) {
            return access;
        }
        var settings = AgentWorkspaceToolAccessMetadata.Read(agent.ConfigurationJson);
        return agent.Permissions.CanUseTools && (access == ProcessStaffingFolderAccess.Write ? settings.CanWriteFiles : settings.CanReadFiles)
            ? access : ProcessStaffingFolderAccess.Unavailable;
    }
}
