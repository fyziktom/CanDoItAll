using System.Text.Json;
using System.Text.RegularExpressions;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.Modules.Projects;

namespace CanDoItAll.Web.Collaboration;

internal sealed record SharedDocumentRequest(string Format, string? NamedReference) {
    private const RegexOptions Matching = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private static readonly Regex Document = new(
        @"\b(pdf|docx|xlsx|pptx|txt|md|csv|json|log|powerpointu?|excelu?|markdownu?|spreadsheet)\b", Matching);
    private static readonly Regex Output = new(
        @"\b(?<presentation>pptx|powerpointu?|presentation|slide deck|prezentac[iíe])\b|\b(?<sheet>xlsx|excelu?|spreadsheet)\b|\b(?<text>txt|textov[ýy] soubor|(?:plain )?text file)\b|\b(?<markdown>md|markdownu?)\b", Matching);
    private static readonly Regex Create = new(
        @"\b(create|make|generate|build|prepare|produce|convert|turn|export|save|ud[eě]lej|vytvo[rř](it)?|vygeneruj|p[rř]iprav|zpracuj|ulo[zž]|p[rř]eve[dď]|exportuj|sestav)\b", Matching);
    private static readonly Regex Source = new(@"\b(from|based on|using|z|ze|podle|dle|pomoc[ií])\s+(the\s+)?$", Matching);
    private static readonly Regex OutputName = new(
        @"\b(s n[aá]zvem|s[e]? jm[eé]nem|pojmenovan[ýy]|nazvan[ýy]|named|called|save as|ulo[zž] jako)\s+[""'„“«]?[^.""'“”»?!,;:/\\]+\.$|" +
        @"\b(vytvo[rř](it)?|vygeneruj|create|generate)\s+(?:a |an |nov[ýy] |new )?(?:textov[ýy] |(?:plain )?text )?(?:soubor |file )?[""'„“«]?[\w.\-]+$", Matching);
    private static readonly Regex ProjectCommand = new(
        @"\b(add|save|attach|upload|publish) (it |this |the )?((generated |new )?(pptx|xlsx|md|txt|document|file|presentation|spreadsheet|deck) )?(as an? asset )?(to|in|into) (this|the|our|the current) project\b|" +
        @"\b(p[rř]idej|ulo[zž]|nahraj|p[rř]ilo[zž]) (ji |ho |jej |to |prezentaci |soubor |v[ýy]sledek |pptx |xlsx |md |txt )?(jako (asset|soubor|p[rř][ií]lohu) )?do (tohoto |aktu[aá]ln[ií]ho )?projektu\b", Matching);
    private static readonly Regex Caution = new(
        @"[?""'«»„“”‘’\x60]|^\s*>|\b(no|not|never|without|private|draft|if|unless|example|would|could|should|another|other|instead|how|whether|explain|only|later|ne|nep[rř]id\w*|neukl\w*|nenahr\w*|nech\w*|bez|soukrom\w*|koncept\w*|jen|pouze|pokud|kdyby\w*|jin[eé]\w*|p[rř][ií]klad\w*|a[zž]|pozd[eě]ji|jak|vysv[eě]tli)\b", Matching | RegexOptions.Multiline);

    private static readonly Regex Directive = new(@"(^|[.,!]|\b(and|then|a|potom|pak)\b)\s*(please|pros[ií]m)?\s*$", Matching);

    internal static bool RequestsProjectCopy(string question) =>
        !Caution.IsMatch(question) && ProjectCommand.Match(question) is { Success: true } command &&
        Directive.IsMatch(question[..command.Index]) &&
        question[(command.Index + command.Length)..].Trim().TrimEnd('.', '!').Length == 0;

    internal static ReplyDocumentFormat? RequestedFormat(string question) {
        var create = Create.Match(question);
        if (!create.Success) {
            return null;
        }
        foreach (Match match in Output.Matches(question, create.Index + create.Length)) {
            var prefix = question[..match.Index];
            if (prefix.EndsWith('.') && !OutputName.IsMatch(prefix) || Source.IsMatch(prefix)) {
                continue;
            }
            if (match.Groups["presentation"].Success) {
                return ReplyDocumentFormat.Presentation;
            }
            if (match.Groups["sheet"].Success) {
                return ReplyDocumentFormat.Spreadsheet;
            }
            return match.Groups["text"].Success ? ReplyDocumentFormat.Text : ReplyDocumentFormat.Markdown;
        }
        return null;
    }

    internal static IReadOnlyList<SharedDocumentRequest> Inputs(string question, SharedAttachment? selected, IReadOnlyList<LlmAttachment> uploads) {
        var output = RequestedFormat(question);
        var inputs = new List<SharedDocumentRequest>();
        foreach (var word in Document.EnumerateMatches(question)) {
            var named = word.Index >= 2 && question[word.Index - 1] == '.' && !char.IsWhiteSpace(question[word.Index - 2]);
            var extension = question.Substring(word.Index, word.Length).ToUpperInvariant();
            var format = extension switch {
                "POWERPOINT" or "POWERPOINTU" when !named => "PPTX",
                "EXCEL" or "EXCELU" or "SPREADSHEET" when !named => "XLSX",
                "MARKDOWN" or "MARKDOWNU" when !named => "MD",
                _ => extension
            };
            if (named && format == output?.Extension() && OutputName.IsMatch(question[..word.Index])) {
                continue;
            }
            if (!named && (format == output?.Extension() || format is "LOG" or "JSON" ||
                format == "MD" && (extension == "MD" || !Source.IsMatch(question[..word.Index])))) {
                continue;
            }
            var request = new SharedDocumentRequest(format, named ? question[..(word.Index + word.Length)] : null);
            if ((selected is null || !request.Matches(selected.Name)) && !uploads.Any(item => request.Matches(item.Name)) &&
                !inputs.Contains(request)) {
                inputs.Add(request);
            }
        }
        inputs.RemoveAll(request => request.NamedReference is null &&
            inputs.Any(other => other.Format == request.Format && other.NamedReference is not null));
        return inputs;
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

internal static class SharedPresentation {
    internal static readonly LlmResponseFormat Format = new(true, """
        {"type":"object","additionalProperties":false,"required":["clarification","name","slides"],"properties":{
          "clarification":{"type":["string","null"]},
          "name":{"type":"string"},
          "slides":{"type":"array","items":{"type":"object","additionalProperties":false,"required":["title","lines","notes"],
            "properties":{"title":{"type":"string"},"lines":{"type":"array","items":{"type":"string"}},"notes":{"type":"string"}}}}
        }}
        """, "project_presentation");

    internal const string Instructions = """
        Produce the PowerPoint source for the host's built-in presentation renderer. The host will build the editable .pptx and handle sharing separately. No external tool call is needed.
        Return only JSON with name (requested base name or a concise name based on the subject, without extension or path) and slides.
        Each slide has a title, an array of individual body lines, and plain speaker notes (empty if unused). No separator lines or code fences.
        Use the user's language, verified facts and specific figures from provided material. Do not mention tools or claim the file was saved.
        """;

    private sealed record Source(string Name, Slide[] Slides);
    private sealed record Slide(string Title, string[] Lines, string Notes);

    internal static SharedGeneratedDocument Parse(string json) {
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
}
