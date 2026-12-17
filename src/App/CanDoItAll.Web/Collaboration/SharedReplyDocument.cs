using System.Globalization;
using System.Text;
using CanDoItAll.Tools.Documents;
using ClosedXML.Excel;

namespace CanDoItAll.Web.Collaboration;

internal enum ReplyDocumentFormat { Markdown, Text, Spreadsheet, Presentation }

internal static class ReplyDocumentFormats {
    internal static string Extension(this ReplyDocumentFormat format) => format switch {
        ReplyDocumentFormat.Markdown => "MD",
        ReplyDocumentFormat.Text => "TXT",
        ReplyDocumentFormat.Spreadsheet => "XLSX",
        ReplyDocumentFormat.Presentation => "PPTX",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };
}

internal sealed record SharedReplyDocument(string Name, byte[] Content) {
    internal const int MaxLength = 20000;
    internal const string PresentationInstructions = """
        Write the presentation text in the user's language, without code fences or commentary.
        Use up to 24 slides. Supply a plain title (70 characters maximum), then at most
        8 short lines (480 characters total). Keep every field on a single line.
        On a multi-slide deck open with a clear title and exactly one plain subtitle of
        at most 120 characters. No list on the cover. Give each slide a distinct takeaway.
        Use a distinct visual structure for each idea. For paired findings or alternatives give
        two or three plain lines without bullets, at most 80 characters each, to create
        editable highlights. Never repeat that structure on consecutive slides. Use a one-line
        conclusion and at least one native table when the source compares product features.
        Move evidence and context to notes.
        Use at most one bulleted slide per deck. Reserve '- ' for a real checklist and '1. ', '2. '
        for an ordered sequence. For comparisons, put a
        pipe table alone under the title, with outer pipes, 2-4 columns, a header row and 1-5
        data rows. Keep cells under 24 characters. When comparing source numbers with the same
        unit, use a native chart instead. Write 'Chart: Measure (unit)' just below the title
        then 2-5 lines like 'Label | 124.5' with short labels and decimal points. No extra pipes,
        currency signs or units in values. Put attribution or presenter detail in notes.
        Keep the control word 'Chart: ' in English. Keep source figures, units and qualifiers exact.
        """;

    internal static SharedReplyDocument Create(ReplyDocumentFormat format, string name, string text) {
        name = name.Trim();
        var suffix = "." + format.Extension();
        if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) {
            name = name[..^suffix.Length].TrimEnd();
        }
        if (string.IsNullOrWhiteSpace(name) || name.Length > 160 || name.EndsWith('.') ||
            name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c))) {
            throw new ArgumentException("Enter a file name without folders, up to 160 characters.");
        }
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength) {
            throw new ArgumentException("Enter up to 20,000 characters to share.");
        }
        return format switch {
            ReplyDocumentFormat.Markdown => new(name + ".md", Encoding.UTF8.GetBytes(text)),
            ReplyDocumentFormat.Text => new(name + ".txt", Encoding.UTF8.GetBytes(text)),
            ReplyDocumentFormat.Spreadsheet => new(name + ".xlsx", Table(text)),
            ReplyDocumentFormat.Presentation => new(name + ".pptx", Slides(text)),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
    }

    private static byte[] Table(string text) {
        var lines = text.ReplaceLineEndings("\n").Trim('\n').Split('\n');
        var separator = text.Contains('\t') ? '\t' : '|';
        var borders = separator == '|' && lines.All(line => line.Trim() is ['|', .., '|']);
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Report");
        var row = 0;
        foreach (var line in lines) {
            var values = (borders ? line.Trim()[1..^1] : line).Split(separator);
            if (values.Length > 64 || row >= 1000) {
                throw new ArgumentException("Use up to 1,000 rows and 64 columns.");
            }
            if (row == 1 && separator == '|' && values.All(value => value.Trim().Trim(':') is { Length: >= 3 } rule && rule.All(c => c == '-'))) {
                continue;
            }
            row++;
            for (var index = 0; index < values.Length; index++) {
                var value = values[index].Trim();
                var cell = sheet.Cell(row, index + 1);
                if (double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) &&
                    (number.ToString(CultureInfo.InvariantCulture) == value ||
                     value.Contains('.') && number.ToString(CultureInfo.InvariantCulture) == value.TrimEnd('0').TrimEnd('.'))) {
                    cell.Value = number;
                } else {
                    cell.Value = value;
                }
            }
        }
        sheet.Row(1).Style.Font.Bold = true;
        sheet.ColumnsUsed().Width = 24;
        sheet.RangeUsed()?.Style.Alignment.SetWrapText();
        using var data = new MemoryStream();
        workbook.SaveAs(data);
        return data.ToArray();
    }

    private static byte[] Slides(string text) {
        var sections = text.ReplaceLineEndings("\n").Split("\n---\n");
        if (sections.Length > 24) {
            throw new ArgumentException("Use up to 24 slides.");
        }
        var slides = sections.Select(section => {
            var lines = section.Trim().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) {
                throw new ArgumentException("Each slide must have a title.");
            }
            var title = lines[0].TrimStart('#', ' ');
            const string notesMarker = "Notes: ";
            var notes = lines.Length > 1 && lines[^1].StartsWith(notesMarker, StringComparison.Ordinal)
                ? lines[^1][notesMarker.Length..].Trim()
                : null;
            var body = string.Join('\n', lines, 1, lines.Length - (notes is null ? 1 : 2));
            if (title.Length is 0 or > 70 || body.Length > 480 || body.Count(c => c == '\n') > 7) {
                throw new ArgumentException("Use a title of up to 70 characters and up to eight short lines per slide (480 characters).");
            }
            if (notes?.Length > PresentationDocumentService.MaxNotesLength) {
                throw new ArgumentException($"Use up to {PresentationDocumentService.MaxNotesLength} characters of notes per slide.");
            }
            return new PresentationSlide(title, body) { Notes = notes };
        }).ToArray();
        return PresentationDocumentService.Create(slides, new Dictionary<string, byte[]>());
    }
}
