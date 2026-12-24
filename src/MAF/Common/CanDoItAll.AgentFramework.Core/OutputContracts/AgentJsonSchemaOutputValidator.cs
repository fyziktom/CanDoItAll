using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Core;

public static class AgentJsonSchemaOutputValidator
{
    public static void ValidateContract(AgentJsonSchemaOutputContract contract) {
        ArgumentNullException.ThrowIfNull(contract);
        _ = AgentJsonSchemaOutputContractProcessor.Prepare(contract);
    }

    public static AgentJsonSchemaOutputResult Validate(
        string schemaJson,
        string? rawOutput,
        string schemaName = "json_schema_output",
        bool strict = false)
    {
        if (string.IsNullOrWhiteSpace(schemaJson))
        {
            throw new ArgumentException("A JSON Schema is required.", nameof(schemaJson));
        }

        var prepared = AgentJsonSchemaOutputContractProcessor.PrepareResponseFormatValidation(
            ParseSchema(schemaJson), schemaName, strict);
        return AgentJsonSchemaOutputContractProcessor.ValidateOutput(prepared, rawOutput);
    }

    public static void AppendSchemaText(StringBuilder text, string schemaJson, string schemaName) {
        var schema = ParseSchema(schemaJson);
        try {
            _ = AgentJsonSchemaOutputContractProcessor.PrepareResponseFormatValidation(schema, schemaName, strict: false);
            AppendSchemaText(text, schema);
        } catch (InvalidOperationException exception) when (exception is not AgentJsonSchemaOutputContractException) {
            throw new AgentJsonSchemaOutputContractException("agents.structured-output-schema-invalid",
                "Structured output schema contains invalid JSON text.");
        }
    }

    public static void AppendSchemaText(StringBuilder text, JsonElement value) {
        switch (value.ValueKind) {
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject()) {
                    text.Append('\n').Append(property.Name);
                    AppendSchemaText(text, property.Value);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray()) {
                    AppendSchemaText(text, item);
                }
                break;
            case JsonValueKind.String:
                text.Append('\n').Append(value.GetString());
                break;
        }
    }

    private static JsonElement ParseSchema(string schemaJson) {
        try {
            using var document = JsonDocument.Parse(schemaJson);
            return document.RootElement.Clone();
        } catch (JsonException exception) {
            throw new AgentJsonSchemaOutputContractException(
                "agents.structured-output-schema-invalid-json",
                $"Structured output schema is not one complete JSON value: {exception.Message}");
        }
    }
}
