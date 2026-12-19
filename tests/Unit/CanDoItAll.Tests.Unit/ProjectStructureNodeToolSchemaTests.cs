using System.Text.Json;
using CanDoItAll.AgentFramework.Maf;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Workbench;
using Microsoft.Extensions.AI;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed class ProjectStructureNodeToolSchemaTests {
    private static AIFunction CreateTool() => AIFunctionFactory.Create(
        (Guid projectId, ProjectStructureNodeCreateInput request) => request.Title,
        ProjectStructureNodeToolSchema.Options(ProjectStructureToolPolicy.ProjectStructureNodeCreate, "Create a node"));

    [Fact]
    public async Task Create_exposes_the_converter_fields_and_rejects_quoted_payloads_before_a_corrected_call() {
        var function = CreateTool();
        var schema = function.JsonSchema.GetProperty("properties").GetProperty("request");
        Assert.Equal("object", schema.GetProperty("type").GetString());
        var properties = schema.GetProperty("properties");
        foreach (var name in new[] { "parentNodeKey", "objectType", "objectSubtype", "notes", "title", "metadata", "metadataJson" }) {
            Assert.True(properties.TryGetProperty(name, out _), name);
        }

        const string payload = """
            {"objectType":"ProjectBlock","objectSubtype":"operations","title":"Process note","notes":"private notes","parentNodeKey":"process-run:123"}
            """;
        var arguments = new AIFunctionArguments {
            ["projectId"] = Guid.NewGuid(),
            ["request"] = JsonSerializer.SerializeToElement(payload)
        };
        Assert.True(MafToolArgumentBindingFailureMapper.TryCreatePreInvocationFailure(function, arguments, out var failure));
        Assert.Equal(AgentToolEffectState.NotCommitted, failure.EffectState);
        Assert.Contains("$.request", failure.Message, StringComparison.Ordinal);
        Assert.Contains("nested JSON object", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private notes", failure.Message, StringComparison.Ordinal);
        arguments["request"] = JsonSerializer.Deserialize<JsonElement>(payload);
        Assert.False(MafToolArgumentBindingFailureMapper.TryCreatePreInvocationFailure(function, arguments, out var unexpected), unexpected?.Message);
        Assert.Equal("Process note", (await function.InvokeAsync(arguments))?.ToString());
    }

    [Fact]
    public void Edit_rejects_a_missing_or_null_state_and_accepts_a_canonical_snapshot() {
        var function = AIFunctionFactory.Create(
            (Guid projectId, string nodeId, ProjectStructureNodeEditInput request) => request.Title,
            ProjectStructureNodeToolSchema.Options(ProjectStructureToolPolicy.ProjectStructureNodeUpdate, "Update a node"));
        var schema = function.JsonSchema.GetProperty("properties").GetProperty("request");
        Assert.Equal("object", schema.GetProperty("type").GetString());
        Assert.True(schema.GetProperty("properties").GetProperty("expectedState").GetProperty("properties").TryGetProperty("recordId", out _));
        var arguments = new AIFunctionArguments {
            ["projectId"] = Guid.NewGuid(),
            ["nodeId"] = "custom:123",
            ["request"] = JsonSerializer.SerializeToElement(new { title = "Revised" })
        };
        Assert.True(MafToolArgumentBindingFailureMapper.TryCreatePreInvocationFailure(function, arguments, out var failure));
        Assert.Contains("$.request.expectedState", failure.Message, StringComparison.Ordinal);
        Assert.Equal(AgentToolEffectState.NotCommitted, failure.EffectState);
        arguments["request"] = JsonSerializer.SerializeToElement(new { expectedState = (object?)null });
        Assert.True(MafToolArgumentBindingFailureMapper.TryCreatePreInvocationFailure(function, arguments, out var missing));
        Assert.Contains("$.request.expectedState", missing.Message, StringComparison.Ordinal);

        var state = new {
            project = new { databaseProfileId = Guid.NewGuid(), projectId = arguments["projectId"], lifetimeId = Guid.NewGuid() },
            recordId = Guid.NewGuid(),
            nodeId = arguments["nodeId"],
            content = new { value = new string('a', 64) }
        };
        arguments["request"] = JsonSerializer.SerializeToElement(new { expectedState = state, title = "Revised" });
        Assert.False(MafToolArgumentBindingFailureMapper.TryCreatePreInvocationFailure(function, arguments, out var unexpected), unexpected?.Message);
    }
}
