using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace CanDoItAll.Modules.Workbench;

internal static class ProjectStructureNodeToolSchema {
    public static AIFunctionFactoryOptions Options(string name, string description) => new() {
        Name = name,
        Description = description,
        JsonSchemaCreateOptions = new AIJsonSchemaCreateOptions {
            TransformSchemaNode = (context, schema) => {
                var type = context.TypeInfo.Type;
                if (type == typeof(ProjectStructureNodeCreateInput)) {
                    return RequestSchema<ProjectStructureNodeCreateInputJsonConverter.ProjectStructureNodeCreateJsonModel>(create: true);
                }
                return type == typeof(ProjectStructureNodeEditInput)
                    ? RequestSchema<ProjectStructureNodeEditInputJsonConverter.ProjectStructureNodeEditJsonModel>(create: false)
                    : schema;
            }
        }
    };

    // JsonConverter hides the request properties from schema inference. Use its wire model, including metadata aliases.
    private static JsonObject RequestSchema<T>(bool create) {
        var schema = AIJsonUtilities.CreateJsonSchema(typeof(T), "Pass a nested JSON object. Do not encode the object as a string.");
        var request = JsonNode.Parse(schema.GetRawText())!.AsObject();
        var properties = request["properties"]!.AsObject();
        properties["objectType"] = new JsonObject {
            ["type"] = create ? new JsonArray("string", "integer") : new JsonArray("string", "integer", "null"),
            ["description"] = "Use the canonical node type name, for example ProjectBlock, with a separate lowercase objectSubtype."
        };
        properties["metadata"] = new JsonObject { ["type"] = new JsonArray("object", "null") };
        if (!create) {
            properties["expectedState"]!["type"] = "object";
        }
        request["required"] = new JsonArray(create ? "objectType" : "expectedState");
        return request;
    }
}
