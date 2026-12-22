using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Definitions;

namespace CanDoItAll.AgentFramework.Core;

internal static class WorkflowDecisionValidator {
    internal static void AddIssues(WorkflowNode node, WorkflowGraph graph, List<WorkflowValidationIssue> issues) {
        var settings = node.Settings;
        if (node.Kind != WorkflowNodeKind.LlmCall || settings.ExecutorId is not null ||
            settings.AgentId is not null || settings.SubworkflowId is not null || settings.ExternalRequestKind is not null ||
            settings.ProviderProfileId is not { } id || id == Guid.Empty || string.IsNullOrWhiteSpace(settings.Model) ||
            settings.Instructions is not { Length: > 0 and <= DecisionQuestionPolicy.MaximumText } ||
            settings.Decision is not { IsValid: true }) {
            issues.Add(new(WorkflowValidationIssueCode.InvalidProviderModel,
                $"Decision node '{node.Id}' must pin a prepared call, question, input, thresholds and provider target.", node.Id));
        }

        HashSet<string> required = [WorkflowDecisionBinding.Yes, WorkflowDecisionBinding.No, WorkflowDecisionBinding.Uncertain];
        foreach (var edge in graph.Edges.Where(edge => edge.SourceNodeId == node.Id)) {
            var route = edge.Routing;
            if (edge.Kind == WorkflowEdgeKind.Conditional && route is { Kind: WorkflowRouteKind.SwitchCase,
                    JsonPath: WorkflowDecisionBinding.OutcomePath, ExpectedValueKind: WorkflowRouteValueKind.String } &&
                TryReadOutcome(route.ExpectedValueJson) is { } outcome && required.Remove(outcome)) {
                continue;
            }
            issues.Add(new(WorkflowValidationIssueCode.InvalidRouteDefinition,
                "Decision branches require unique switch cases for yes, no and uncertain at $.outcome.", node.Id, edge.Id));
        }
        if (required.Count != 0) {
            issues.Add(new(WorkflowValidationIssueCode.InvalidRouteDefinition,
                $"Decision node '{node.Id}' is missing branches for {string.Join(", ", required)}.", node.Id));
        }
    }

    private static string? TryReadOutcome(string? json) {
        try {
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<string>(json);
        } catch (JsonException) {
            return null;
        }
    }
}
