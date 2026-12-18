using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.FileSystem;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Processes;

internal readonly record struct ProcessStaffingFolderReadiness(ProcessStaffingFolderAccess Access, bool RestrictedByLauncher = false) {
    public static ProcessStaffingFolderReadiness Evaluate(AgentProcessRoleReadinessRequest step,
        IReadOnlyDictionary<string, string> variables, ProcessLaunchAgentCeiling? ceiling, IExternalTargetPathRegistryFactory? registries) {
        var grantsRunAccess = ProcessExecutionMetadataBuilder.ShouldGroundExternalTargetAliases(step.AllowedOperations, step.OperationTargetScope);
        var writesExternalArtifact = step.AllowedOperations.Contains(ProcessOperationContractNames.WriteExternalArtifactDestination, StringComparer.OrdinalIgnoreCase);
        if (!grantsRunAccess && !writesExternalArtifact) {
            return new(ProcessStaffingFolderAccess.NotRequested);
        }

        var aliases = ProcessExecutionMetadataBuilder.ResolveTrustedExternalTargetAliases(variables);
        if (aliases.Count == 0) {
            var hasConfiguredTarget = ProcessProductRootResolver.ResolveInspectableProductRoot(variables).Kind != ProcessProductRootResolutionKind.NotConfigured ||
                variables.Any(pair => ProcessExecutionMetadataBuilder.TrustedExternalTargetVariableNames.Contains(pair.Key) &&
                    !string.IsNullOrWhiteSpace(pair.Value));
            return new(writesExternalArtifact || hasConfiguredTarget ? ProcessStaffingFolderAccess.Unavailable : ProcessStaffingFolderAccess.NotRequested);
        }

        var writable = ProcessExecutionMetadataBuilder.AllowsProductMutation(step.AllowedOperations, step.OperationTargetScope);
        if (registries is null || !grantsRunAccess || writesExternalArtifact && !writable) {
            return new(ProcessStaffingFolderAccess.Unavailable);
        }
        var authority = ceiling is null ? null : new EffectiveExternalTargetAccessScope(ceiling.WritableExternalTargetAliases, ceiling.ReadOnlyExternalTargetAliases);
        try {
            var registry = registries.CreateForInspection(ProcessExternalTargetRootBindingResolver.Resolve(variables, aliases));
            var targets = aliases.ToHashSet(ExternalTargetAliasCodec.EqualityComparer);
            foreach (var pair in variables.Where(pair => ProcessExecutionMetadataBuilder.TrustedExternalTargetVariableNames.Contains(pair.Key) &&
                Path.IsPathFullyQualified(pair.Value))) {
                if (!registry.TryCreateAlias(pair.Value, out var target) || !aliases.Any(root => ExternalTargetAliasCodec.IsAliasWithinRoot(target, root))) {
                    return new(ProcessStaffingFolderAccess.Unavailable);
                }
                targets.Add(target);
            }
            bool MayUseParent(string parent) => registry.TryCreateAlias(parent, out var alias) &&
                aliases.Any(grant => ExternalTargetAliasCodec.IsAliasWithinRoot(alias, grant)) && (authority is null || authority.CanWrite(alias));
            foreach (var alias in targets) {
                if (authority is not null && !(writable ? authority.CanWrite(alias) : authority.CanRead(alias))) {
                    return new(ProcessStaffingFolderAccess.Unavailable, RestrictedByLauncher: true);
                }
                if (registry.TryResolve(alias, out var path, out _) != ExternalTargetAliasResolutionKind.Resolved ||
                    !DirectoryAccessProbe.CanAccess(path, writable, MayUseParent)) {
                    return new(ProcessStaffingFolderAccess.Unavailable);
                }
            }
        } catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            return new(ProcessStaffingFolderAccess.Unavailable);
        }
        return new(writable ? ProcessStaffingFolderAccess.Write : ProcessStaffingFolderAccess.Read);
    }

    public ProcessStaffingFolderAccess ForAgent(AgentDefinition agent) {
        if (Access is not (ProcessStaffingFolderAccess.Read or ProcessStaffingFolderAccess.Write)) {
            return Access;
        }
        var settings = AgentWorkspaceToolAccessMetadata.Read(agent.ConfigurationJson);
        return agent.Permissions.CanUseTools && (Access == ProcessStaffingFolderAccess.Write ? settings.CanWriteFiles : settings.CanReadFiles)
            ? Access : ProcessStaffingFolderAccess.Unavailable;
    }
}
