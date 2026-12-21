using System.Text.Json;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Core;

namespace CanDoItAll.Processes.Runtime;

public static class ProcessRuntimeLaunchVariables
{
    public const string ParentProcessRunId = "ParentProcessRunId";
    public const string ParentProcessStepId = "ParentProcessStepId";
    public const string SubprocessDefinitionKey = "SubprocessDefinitionKey";
    public const string SubprocessLiveRunProfileKey = "SubprocessLiveRunProfileKey";
    public const string ParentRequiredArtifactRefs = "ParentRequiredArtifactRefs";
    public const string ParentRequiredArtifactBindings = "ParentRequiredArtifactBindings";
    public const string ProductCompletionRequiredPaths = "ProductCompletionRequiredPaths";
    public const string ProductCompletionRequiredPathsByStep = "ProductCompletionRequiredPathsByStep";
    public const string ProductCompletionRequiredFileContentChecks = "ProductCompletionRequiredFileContentChecks";
    public const string ProductCompletionRequiredFileContentChecksByStep = "ProductCompletionRequiredFileContentChecksByStep";
    public const string ProductCompletionRequiredToolReceipts = "ProductCompletionRequiredToolReceipts";
    public const string ProductCompletionRequiredToolReceiptsByStep = "ProductCompletionRequiredToolReceiptsByStep";
    public const string ProductMutationRequiredBranchOutcomeKeys = "ProductMutationRequiredBranchOutcomeKeys";
    public const string ProductMutationRequiredBranchOutcomeKeysByStep = "ProductMutationRequiredBranchOutcomeKeysByStep";
    public const string ProductMutationBeforeManagedOutputRequiredStepKeys = "ProductMutationBeforeManagedOutputRequiredStepKeys";
    public const string ProductMutationToolNames = "ProductMutationToolNames";
    public const string RuntimeRoutedBranchOutcomeKeys = "RuntimeRoutedBranchOutcomeKeys";
    public const string RuntimeRoutedBranchOutcomeKeysByStep = "RuntimeRoutedBranchOutcomeKeysByStep";
    public const string ExecutorPreferredSpecializationTags = "ExecutorPreferredSpecializationTags";
    public const string ProductSourceInspectionRequiredStepKeys = "ProductSourceInspectionRequiredStepKeys";
    public const string ProductSourceInspectionRequiredBranchOutcomeKeysByStep = "ProductSourceInspectionRequiredBranchOutcomeKeysByStep";
    public const string ProductSourceInspectionExcludedPathFragmentsByStep = "ProductSourceInspectionExcludedPathFragmentsByStep";
    public const string CompletionIssueRoutes = "CompletionIssueRoutes";
    public const string CompletionIssueRoutesByStep = "CompletionIssueRoutesByStep";
    public const string AcceptanceCriteriaMatrix = "AcceptanceCriteriaMatrix";
    public const string AcceptanceCriteriaAcceptedBranchOutcomeKeys = "AcceptanceCriteriaAcceptedBranchOutcomeKeys";
    public const string ProductAcceptanceCriteriaContract = "ProductAcceptanceCriteriaContract";
    public const string ProcessStepScopedLaunchVariablePrefixesByStep = "ProcessStepScopedLaunchVariablePrefixesByStep";
    public const string ProcessDefinitionKey = "ProcessDefinitionKey";
    public const string ProcessDefinitionName = "ProcessDefinitionName";
    public const string ProcessStepKind = "ProcessStepKind";
    public const string ProcessStepSubprocessContractJson = "ProcessStepSubprocessContractJson";
    public const string ProcessStepDeterministicToolPlanDescriptorJson = "ProcessStepDeterministicToolPlanDescriptorJson";
    public const string ProcessStepScriptHelperDescriptorJson = "ProcessStepScriptHelperDescriptorJson";
    public const string ProcessStepRuntimeOwnedExecutorKey = "ProcessStepRuntimeOwnedExecutorKey";
    public const string ProcessStepModelDecisionJson = "ProcessStepModelDecisionJson";
    public const string ProcessStepCompletionDispositionJson = "ProcessStepCompletionDispositionJson";
    public const string ProcessStepSubprocessDefinitionKey = "ProcessStepSubprocessDefinitionKey";
    public const string ProjectId = "ProjectId";
    public const string ProjectNodeId = "ProjectNodeId";
    public const string ProjectName = "ProjectName";
    public const string ProductRoot = "ProductRoot";
    public const string OutputRoot = "OutputRoot";
    public const string ExternalTargetRoot = "ExternalTargetRoot";
    public const string ProductRootAlias = "ProductRootAlias";
    public const string OutputRootAlias = "OutputRootAlias";
    public const string WorkspaceAlias = "WorkspaceAlias";
    public const string ExternalTargetRootBindings = "ExternalTargetRootBindings";

    public static IReadOnlyDictionary<string, string> CreateParentRunLookup(ProcessRunId parentRunId)
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ParentProcessRunId] = parentRunId.ToString()
        };
    }

    public static IReadOnlyDictionary<string, string> CreateParentStepLookup(
        ProcessRunId parentRunId,
        ProcessStepInstanceId parentStepId)
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ParentProcessRunId] = parentRunId.ToString(),
            [ParentProcessStepId] = parentStepId.ToString()
        };
    }

    public static bool TryReadParentRunId(
        IReadOnlyDictionary<string, string> launchVariables,
        out ProcessRunId parentRunId)
    {
        parentRunId = default;
        if (!TryReadGuid(launchVariables, ParentProcessRunId, out var value))
        {
            return false;
        }

        parentRunId = new ProcessRunId(value);
        return true;
    }

    public static bool TryReadParentStepId(
        IReadOnlyDictionary<string, string> launchVariables,
        out ProcessStepInstanceId parentStepId)
    {
        parentStepId = default;
        if (!TryReadGuid(launchVariables, ParentProcessStepId, out var value))
        {
            return false;
        }

        parentStepId = new ProcessStepInstanceId(value);
        return true;
    }

    public static bool TryReadParentStep(
        IReadOnlyDictionary<string, string> launchVariables,
        out ProcessRuntimeParentStepReference parentStep)
    {
        parentStep = default;
        if (!TryReadParentRunId(launchVariables, out var parentRunId) ||
            !TryReadParentStepId(launchVariables, out var parentStepId))
        {
            return false;
        }

        parentStep = new ProcessRuntimeParentStepReference(parentRunId, parentStepId);
        return true;
    }

    public static bool TryReadProcessDefinitionName(
        IReadOnlyDictionary<string, string> launchVariables,
        out string definitionName)
    {
        definitionName = string.Empty;
        if (!TryReadNonEmptyString(launchVariables, ProcessDefinitionName, out var value))
        {
            return false;
        }

        definitionName = value;
        return true;
    }

    public static bool TryReadProcessStepSubprocessDefinitionKey(
        IReadOnlyDictionary<string, string> launchVariables,
        out string definitionKey)
    {
        definitionKey = string.Empty;
        if (!TryReadNonEmptyString(launchVariables, ProcessStepSubprocessDefinitionKey, out var value))
        {
            return false;
        }

        definitionKey = value;
        return true;
    }

    public static bool TryReadProcessStepRuntimeOwnedExecutorKey(
        IReadOnlyDictionary<string, string> launchVariables,
        out string executorKey)
    {
        executorKey = string.Empty;
        if (!TryReadNonEmptyString(launchVariables, ProcessStepRuntimeOwnedExecutorKey, out var value))
        {
            return false;
        }

        executorKey = value;
        return true;
    }

    public static string SerializeParentRequiredArtifactRefs(IEnumerable<string> artifactRefs)
    {
        ArgumentNullException.ThrowIfNull(artifactRefs);

        var normalized = artifactRefs
            .Where(artifactRef => !string.IsNullOrWhiteSpace(artifactRef))
            .Select(artifactRef => artifactRef.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return JsonSerializer.Serialize(normalized, ProcessRuntimeLaunchVariableJson.Options);
    }

    public static bool TryReadParentRequiredArtifactRefs(
        IReadOnlyDictionary<string, string> launchVariables,
        out IReadOnlyList<string> artifactRefs)
    {
        artifactRefs = [];
        if (!TryReadNonEmptyString(launchVariables, ParentRequiredArtifactRefs, out var value))
        {
            return false;
        }

        try
        {
            var deserialized = JsonSerializer.Deserialize<string[]>(
                value,
                ProcessRuntimeLaunchVariableJson.Options);
            if (deserialized is null)
            {
                return false;
            }

            artifactRefs = deserialized
                .Where(artifactRef => !string.IsNullOrWhiteSpace(artifactRef))
                .Select(artifactRef => artifactRef.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            return artifactRefs.Count > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string SerializeParentRequiredArtifactBindings(
        IEnumerable<ProcessParentArtifactBindingRef> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);

        var normalized = bindings
            .Where(binding =>
                !string.IsNullOrWhiteSpace(binding.SourceStepKey) &&
                !string.IsNullOrWhiteSpace(binding.ArtifactExpectationKey) &&
                !string.IsNullOrWhiteSpace(binding.ArtifactRef))
            .Select(binding => new ProcessParentArtifactBindingRef(
                binding.SourceStepKey.Trim(),
                binding.ArtifactExpectationKey.Trim(),
                binding.ArtifactRef.Trim()))
            .Distinct()
            .OrderBy(binding => binding.SourceStepKey, StringComparer.OrdinalIgnoreCase)
            .ThenBy(binding => binding.ArtifactExpectationKey, StringComparer.OrdinalIgnoreCase)
            .ThenBy(binding => binding.ArtifactRef, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return JsonSerializer.Serialize(normalized, ProcessRuntimeLaunchVariableJson.Options);
    }

    public static bool TryReadParentRequiredArtifactBindings(
        IReadOnlyDictionary<string, string> launchVariables,
        out IReadOnlyList<ProcessParentArtifactBindingRef> bindings)
    {
        bindings = [];
        if (!TryReadNonEmptyString(launchVariables, ParentRequiredArtifactBindings, out var value))
        {
            return false;
        }

        try
        {
            var deserialized = JsonSerializer.Deserialize<ProcessParentArtifactBindingRef[]>(
                value,
                ProcessRuntimeLaunchVariableJson.Options);
            if (deserialized is null)
            {
                return false;
            }

            bindings = deserialized
                .Where(binding =>
                    !string.IsNullOrWhiteSpace(binding.SourceStepKey) &&
                    !string.IsNullOrWhiteSpace(binding.ArtifactExpectationKey) &&
                    !string.IsNullOrWhiteSpace(binding.ArtifactRef))
                .Select(binding => new ProcessParentArtifactBindingRef(
                    binding.SourceStepKey.Trim(),
                    binding.ArtifactExpectationKey.Trim(),
                    binding.ArtifactRef.Trim()))
                .Distinct()
                .OrderBy(binding => binding.SourceStepKey, StringComparer.OrdinalIgnoreCase)
                .ThenBy(binding => binding.ArtifactExpectationKey, StringComparer.OrdinalIgnoreCase)
                .ThenBy(binding => binding.ArtifactRef, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return bindings.Count > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string SerializeProcessStepSubprocessContract(ProcessSubprocessContract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return JsonSerializer.Serialize(contract, ProcessRuntimeLaunchVariableJson.Options);
    }

    public static bool TryReadProcessStepSubprocessContract(
        IReadOnlyDictionary<string, string> launchVariables,
        out ProcessSubprocessContract contract)
    {
        contract = new ProcessSubprocessContract();
        if (!TryReadNonEmptyString(launchVariables, ProcessStepSubprocessContractJson, out var value))
        {
            return false;
        }

        try
        {
            var deserialized = JsonSerializer.Deserialize<ProcessSubprocessContract>(
                value,
                ProcessRuntimeLaunchVariableJson.Options);
            if (deserialized is null)
            {
                return false;
            }

            contract = deserialized;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string SerializeProcessStepScriptHelperDescriptor(
        ProcessRuntimeScriptHelperDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return JsonSerializer.Serialize(descriptor, ProcessRuntimeLaunchVariableJson.Options);
    }

    public static bool TryReadProcessStepScriptHelperDescriptor(
        IReadOnlyDictionary<string, string> launchVariables,
        out ProcessRuntimeScriptHelperDescriptor descriptor)
    {
        descriptor = new ProcessRuntimeScriptHelperDescriptor(string.Empty, string.Empty, string.Empty);
        if (!TryReadNonEmptyString(launchVariables, ProcessStepScriptHelperDescriptorJson, out var value))
        {
            return false;
        }

        try
        {
            var deserialized = JsonSerializer.Deserialize<ProcessRuntimeScriptHelperDescriptor>(
                value,
                ProcessRuntimeLaunchVariableJson.Options);
            if (deserialized is null ||
                string.IsNullOrWhiteSpace(deserialized.ScriptVariableName) ||
                string.IsNullOrWhiteSpace(deserialized.ScriptRefVariableName))
            {
                return false;
            }

            descriptor = deserialized;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string SerializeProcessStepDeterministicToolPlanDescriptor(
        ProcessRuntimeDeterministicToolPlanDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return JsonSerializer.Serialize(descriptor, ProcessRuntimeLaunchVariableJson.Options);
    }

    public static bool TryReadProcessStepDeterministicToolPlanDescriptor(
        IReadOnlyDictionary<string, string> launchVariables,
        out ProcessRuntimeDeterministicToolPlanDescriptor descriptor)
    {
        descriptor = new ProcessRuntimeDeterministicToolPlanDescriptor(
            string.Empty,
            string.Empty,
            string.Empty,
            []);
        if (!TryReadNonEmptyString(
                launchVariables,
                ProcessStepDeterministicToolPlanDescriptorJson,
                out var value))
        {
            return false;
        }

        try
        {
            var deserialized = JsonSerializer.Deserialize<ProcessRuntimeDeterministicToolPlanDescriptor>(
                value,
                ProcessRuntimeLaunchVariableJson.Options);
            if (deserialized is null ||
                string.IsNullOrWhiteSpace(deserialized.PlanKey) ||
                string.IsNullOrWhiteSpace(deserialized.PlanKind) ||
                deserialized.OperationPolicies is null ||
                deserialized.OperationPolicies.Count == 0)
            {
                return false;
            }

            descriptor = deserialized;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string SerializeProcessStepCompletionDisposition(
        ProcessRuntimeCompletionDisposition disposition)
    {
        ArgumentNullException.ThrowIfNull(disposition);
        return JsonSerializer.Serialize(disposition, ProcessRuntimeLaunchVariableJson.Options);
    }

    public static bool TryReadProcessStepCompletionDisposition(
        IReadOnlyDictionary<string, string> launchVariables,
        out ProcessRuntimeCompletionDisposition disposition)
    {
        disposition = new ProcessRuntimeCompletionDisposition(false, []);
        if (!TryReadNonEmptyString(launchVariables, ProcessStepCompletionDispositionJson, out var value))
        {
            return false;
        }

        try
        {
            var deserialized = JsonSerializer.Deserialize<ProcessRuntimeCompletionDisposition>(
                value,
                ProcessRuntimeLaunchVariableJson.Options);
            if (deserialized is null)
            {
                return false;
            }

            disposition = deserialized with
            {
                OpenIssueBranchOutcomeKeys = (deserialized.OpenIssueBranchOutcomeKeys ?? [])
                    .Where(key => !string.IsNullOrWhiteSpace(key))
                    .Select(key => key.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray()
            };
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool AllowsCompletedOutcomeWithOpenIssues(
        IReadOnlyDictionary<string, string> launchVariables,
        string? branchOutcomeKey)
        => TryReadProcessStepCompletionDisposition(launchVariables, out var disposition) &&
           disposition.AllowsOpenIssuesFor(branchOutcomeKey);

    public static bool TryReadProjectId(
        IReadOnlyDictionary<string, string> launchVariables,
        out Guid projectId)
    {
        projectId = Guid.Empty;
        return TryReadGuid(launchVariables, ProjectId, out projectId);
    }

    public static bool TryReadProjectName(
        IReadOnlyDictionary<string, string> launchVariables,
        out string projectName)
    {
        projectName = string.Empty;
        if (!TryReadNonEmptyString(launchVariables, ProjectName, out var value))
        {
            return false;
        }

        projectName = value;
        return true;
    }

    public static bool TryReadProjectNodeId(
        IReadOnlyDictionary<string, string> launchVariables,
        out string projectNodeId)
    {
        projectNodeId = string.Empty;
        if (!TryReadNonEmptyString(launchVariables, ProjectNodeId, out var value))
        {
            return false;
        }

        projectNodeId = value;
        return true;
    }

    public static bool TryReadParentRunId(
        string launchVariablesJson,
        out ProcessRunId parentRunId)
    {
        parentRunId = default;
        return TryDeserializeLaunchVariables(launchVariablesJson, out var launchVariables) &&
               TryReadParentRunId(launchVariables, out parentRunId);
    }

    public static bool TryReadParentStep(
        string launchVariablesJson,
        out ProcessRuntimeParentStepReference parentStep)
    {
        parentStep = default;
        return TryDeserializeLaunchVariables(launchVariablesJson, out var launchVariables) &&
               TryReadParentStep(launchVariables, out parentStep);
    }

    private static bool TryReadGuid(
        IReadOnlyDictionary<string, string> launchVariables,
        string key,
        out Guid value)
    {
        value = Guid.Empty;
        return launchVariables.TryGetValue(key, out var rawValue) &&
               Guid.TryParse(rawValue, out value) &&
               value != Guid.Empty;
    }

    private static bool TryReadNonEmptyString(
        IReadOnlyDictionary<string, string> launchVariables,
        string key,
        out string value)
    {
        value = string.Empty;
        if (!launchVariables.TryGetValue(key, out var rawValue) ||
            string.IsNullOrWhiteSpace(rawValue))
        {
            return false;
        }

        value = rawValue.Trim();
        return true;
    }

    private static bool TryDeserializeLaunchVariables(
        string launchVariablesJson,
        out IReadOnlyDictionary<string, string> launchVariables)
    {
        launchVariables = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(launchVariablesJson))
        {
            return false;
        }

        try
        {
            var deserialized = JsonSerializer.Deserialize<Dictionary<string, string>>(launchVariablesJson);
            if (deserialized is null)
            {
                return false;
            }

            launchVariables = new Dictionary<string, string>(deserialized, StringComparer.Ordinal);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

internal static class ProcessRuntimeLaunchVariableJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web);
}

public readonly record struct ProcessRuntimeParentStepReference(
    ProcessRunId RunId,
    ProcessStepInstanceId StepInstanceId);

public sealed record ProcessParentArtifactBindingRef(
    string SourceStepKey,
    string ArtifactExpectationKey,
    string ArtifactRef);

public sealed record ProcessRuntimeDeterministicToolPlanDescriptor(
    string PlanKey,
    string PlanKind,
    string ExecutionPlanVariableName,
    IReadOnlyList<ProcessToolOperationExecutionPolicy> OperationPolicies);

public sealed record ProcessRuntimeScriptHelperDescriptor(
    string ScriptVariableName,
    string ScriptRefVariableName,
    string ManifestVariableName,
    string PlanKey = "",
    string PlanKind = "",
    string ExecutionPlanVariableName = "",
    IReadOnlyList<ProcessToolOperationExecutionPolicy>? OperationPolicies = null);
