using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;

namespace CanDoItAll.Web.Collaboration;

internal sealed record SharedGeneratedDocument(string Name, string Text, ReplyDocumentFormat Format = ReplyDocumentFormat.Presentation) {
    private static readonly LlmResponseFormat Workbook = new(true, """
        {"type":"object","additionalProperties":false,"required":["name","rows"],"properties":{
          "name":{"type":"string"},"rows":{"type":"array","items":{"type":"array","items":{"type":"string"}}}
        }}
        """, "project_workbook");
    private static readonly LlmResponseFormat Document = new(true, """
        {"type":"object","additionalProperties":false,"required":["name","text"],"properties":{
          "name":{"type":"string"},"text":{"type":"string"}
        }}
        """, "project_document");

    internal static (LlmResponseFormat Schema, string Instructions, string Stage) Describe(ReplyDocumentFormat format) {
        const string host = """
            The host creates a new downloadable file from your JSON and handles sharing separately.
            Return a short filename in name, without extension, paths or punctuation. Do not claim to save or change the original.
            Use the user's language and verified facts. Limit the combined text to 20,000 characters.
            """;
        return format switch {
            ReplyDocumentFormat.Presentation => (SharedPresentation.Format,
                SharedPresentation.Instructions + "\n" + SharedReplyDocument.PresentationInstructions, "Drafting PowerPoint slides"),
            ReplyDocumentFormat.Spreadsheet => (Workbook, host + "\n" + """
                Return rows as a rectangular array of strings. Include a header with units. No tabs or line breaks inside cells.
                Use plain decimal numbers with decimal points, not formulas. Keep identifiers and leading zeros exact.
                """, "Preparing Excel data"),
            ReplyDocumentFormat.Markdown => (Document, host + "\nReturn the complete Markdown in text without outer fences.", "Writing Markdown"),
            ReplyDocumentFormat.Text => (Document, host + "\nReturn the complete plain text in text.", "Writing text"),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
    }

    private sealed record Sheet(string Name, string[][] Rows);
    private sealed record Body(string Name, string Text);

    internal static SharedGeneratedDocument Parse(ReplyDocumentFormat format, string json) {
        if (format == ReplyDocumentFormat.Presentation) {
            return SharedPresentation.Parse(json);
        }
        if (format == ReplyDocumentFormat.Spreadsheet) {
            var sheet = JsonSerializer.Deserialize<Sheet>(json, JsonSerializerOptions.Web);
            if (sheet is not { Name.Length: > 0, Rows.Length: >= 1 and <= 1000 } ||
                sheet.Rows.Any(row => row is not { Length: >= 1 and <= 64 } || row.Length != sheet.Rows[0].Length ||
                    row.Any(cell => cell is null || cell.IndexOfAny(['\r', '\n', '\t']) >= 0 || row.Length == 1 && cell.Contains('|')))) {
                throw new InvalidDataException("The workbook needs a rectangular grid of single-line cells.");
            }
            return new(sheet.Name, string.Join('\n', sheet.Rows.Select(row => string.Join('\t', row))), format);
        }
        var source = JsonSerializer.Deserialize<Body>(json, JsonSerializerOptions.Web);
        if (source is not { Name.Length: > 0, Text.Length: > 0 }) {
            throw new InvalidDataException("The document is incomplete.");
        }
        return new(source.Name, source.Text, format);
    }

    internal SharedReplyDocument Render() => SharedReplyDocument.Create(Format, Name, Text);
}
