using System.Text.Json;
using System.Text.RegularExpressions;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.Modules.Projects;

namespace CanDoItAll.Web.Collaboration;

internal sealed record SharedDocumentRequest(string Format, string? NamedReference) {
    private static readonly Regex Document = new(
        @"\b(pdf|docx|xlsx|pptx|txt|md|csv|json|log|powerpoint|excel|markdown)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static readonly Regex Presentation = new(
        @"\b(pptx|powerpoint|presentation|slide deck|prezentac[iíe])\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static readonly Regex Create = new(
        @"\b(create|make|generate|build|prepare|produce|convert|turn|export|save|ud[eě]lej|vytvo[rř](it)?|vygeneruj|p[rř]iprav|zpracuj|ulo[zž]|p[rř]eve[dď]|exportuj|sestav)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static bool WantsPresentation(string question) =>
        Presentation.IsMatch(question) && Create.IsMatch(question);

    internal static SharedDocumentRequest? Input(string question, SharedAttachment? selected, IReadOnlyList<LlmAttachment> uploads) {
        var creatingSlides = WantsPresentation(question);
        foreach (var word in Document.EnumerateMatches(question)) {
            var named = word.Index >= 2 && question[word.Index - 1] == '.' && !char.IsWhiteSpace(question[word.Index - 2]);
            var extension = question.Substring(word.Index, word.Length).ToUpperInvariant();
            var format = extension switch {
                "POWERPOINT" when !named => "PPTX",
                "EXCEL" when !named => "XLSX",
                "MARKDOWN" when !named => "MD",
                _ => extension
            };
            if (creatingSlides && format == "PPTX" && !named) {
                continue;
            }
            if (!named && format is "MD" or "LOG" or "JSON") {
                continue;
            }
            var request = new SharedDocumentRequest(format, named ? question[..(word.Index + word.Length)] : null);
            if ((selected is null || !request.Matches(selected.Name)) && !uploads.Any(item => request.Matches(item.Name))) {
                return request;
            }
        }
        return null;
    }

    internal bool Matches(string name) {
        if (!name.EndsWith("." + Format, StringComparison.OrdinalIgnoreCase)) {
            return false;
        }
        if (NamedReference is null) {
            return true;
        }
        var start = NamedReference.Length - name.Length;
        return start >= 0 && NamedReference.EndsWith(name, StringComparison.OrdinalIgnoreCase) &&
            (start == 0 || char.IsWhiteSpace(NamedReference[start - 1]) || "([\"'«„“".Contains(NamedReference[start - 1]));
    }
}

internal sealed record SharedPresentation(string Name, string Text) {
    internal static readonly LlmResponseFormat Format = new(true, """
        {"type":"object","additionalProperties":false,"required":["name","slides"],"properties":{
          "name":{"type":"string"},
          "slides":{"type":"array","items":{"type":"object","additionalProperties":false,"required":["title","lines","notes"],
            "properties":{"title":{"type":"string"},"lines":{"type":"array","items":{"type":"string"}},"notes":{"type":"string"}}}}
        }}
        """, "project_presentation");

    internal const string Instructions = """
        Produce the PowerPoint source for the host's built-in presentation renderer. The host will build the editable .pptx and handle sharing separately. No external tool call is needed.
        Return only JSON with name (a concise safe file name without extension, slashes, quotes or punctuation) and slides.
        Each slide has a title, an array of individual body lines, and plain speaker notes (empty if unused). No separator lines or code fences.
        Use the user's language, verified facts and specific figures from provided material. Do not mention tools or claim the file was saved.
        """;

    private sealed record Source(string Name, Slide[] Slides);
    private sealed record Slide(string Title, string[] Lines, string Notes);

    internal static SharedPresentation Parse(string json) {
        var source = JsonSerializer.Deserialize<Source>(json, JsonSerializerOptions.Web);
        if (source is not { Name.Length: > 0, Slides.Length: >= 1 and <= 24 }) {
            throw new InvalidDataException("The presentation source was incomplete.");
        }
        return new(source.Name, string.Join("\n---\n", source.Slides.Select(ToText)));

        static string ToText(Slide slide) {
            if (slide is not { Lines.Length: <= 8, Notes: not null } || string.IsNullOrWhiteSpace(slide.Title) ||
                slide.Lines.Prepend(slide.Title).Append(slide.Notes).Any(line => line is null || line.Contains('\n') || line.Contains('\r') || line.Trim() == "---")) {
                throw new InvalidDataException("The slide source was invalid.");
            }
            var body = string.Join('\n', slide.Lines.Prepend(slide.Title));
            return string.IsNullOrWhiteSpace(slide.Notes) ? body : $"{body}\nNotes: {slide.Notes}";
        }
    }

    internal SharedReplyDocument Render() => SharedReplyDocument.Create(ReplyDocumentFormat.Presentation, Name, Text);
}
