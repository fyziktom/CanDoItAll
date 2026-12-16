using System.Text;
using System.Text.Json;

namespace CanDoItAll.AgentFramework.Models;

public static class AgentPromptFile {
    public const string Text = "text/plain";
    public const string Pdf = "application/pdf";
    public const string Word = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    public const string Sheet = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string Presentation = "application/vnd.openxmlformats-officedocument.presentationml.presentation";
    public const int MaximumTextBytes = 128 * 1024;
    public const int MaximumBytes = 10 * 1024 * 1024;
    public const string Guidance = "Choose UTF-8 text (up to 128 KiB), PDF, DOCX, XLSX or PPTX. Document support depends on the selected model.";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static string? Detect(string name, ReadOnlySpan<byte> bytes) {
        if (bytes.Length is 0 or > MaximumBytes || string.IsNullOrWhiteSpace(name) || name.Length > 200 ||
            name.Any(char.IsControl) || name.Contains('/') || name.Contains('\\')) {
            return null;
        }
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension == ".pdf") {
            return bytes.StartsWith("%PDF-"u8) ? Pdf : null;
        }
        if (extension is ".docx" or ".xlsx" or ".pptx") {
            if (!bytes.StartsWith("PK\u0003\u0004"u8) || bytes.IndexOf("[Content_Types].xml"u8) < 0) {
                return null;
            }
            return extension switch {
                ".docx" when bytes.IndexOf("word/document.xml"u8) >= 0 => Word,
                ".xlsx" when bytes.IndexOf("xl/workbook.xml"u8) >= 0 => Sheet,
                ".pptx" when bytes.IndexOf("ppt/presentation.xml"u8) >= 0 => Presentation,
                _ => null
            };
        }
        if (bytes.Length > MaximumTextBytes || bytes.Contains((byte)0)) {
            return null;
        }
        try {
            var text = StrictUtf8.GetString(bytes);
            return string.IsNullOrWhiteSpace(text) || text.Any(c => char.IsControl(c) && !char.IsWhiteSpace(c)) ? null : Text;
        } catch (DecoderFallbackException) {
            return null;
        }
    }

    public static string TextPart(string name, ReadOnlySpan<byte> bytes) =>
        JsonSerializer.Serialize(new { FileName = name, Text = StrictUtf8.GetString(bytes) });
}
