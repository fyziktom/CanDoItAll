using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace CanDoItAll.Tools.Documents;

public sealed record PresentationSlidePreview(string Title, string[] Paragraphs, string[][][] Tables,
    PresentationSeries[] Charts, string[] Images, int UnsupportedObjects, string Notes);

public sealed record PresentationSeries(string Name, IReadOnlyList<PresentationPoint> Items);
public sealed record PresentationPoint(string Label, double Value, string SourceValue);

internal sealed class PresentationPreviewReader {
    private int remainingImages = PresentationDocumentService.MaxFileBytes;
    private int remainingNotes = 120_000;

    internal PresentationSlidePreview Read(PresentationSlideSummary summary, SlidePart part, PresentationChart.Data charts) {
        var slide = part.Slide ?? throw new InvalidDataException("Missing slide.");
        var lines = slide.Descendants<P.Shape>().SelectMany(shape => shape.Descendants<A.Paragraph>())
            .Select(Text).Where(line => line.Length > 0).ToArray();
        var tables = slide.Descendants<A.Table>().Select(table =>
            table.Elements<A.TableRow>().Select(row => row.Elements<A.TableCell>().Select(Text).ToArray()).ToArray()).ToArray();
        var images = new List<string>();
        foreach (var picture in slide.Descendants<P.Picture>()) {
            if (picture.BlipFill?.Blip?.Embed?.Value is not { } id || !part.TryGetPartById(id, out var asset) ||
                asset is not ImagePart image || image.ContentType is not ("image/png" or "image/svg+xml" or "image/jpeg")) {
                continue;
            }
            using var stream = image.GetStream(FileMode.Open, FileAccess.Read);
            if (stream.Length > Math.Min(remainingImages, PresentationDocumentService.MaxImageBytes)) {
                continue;
            }
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            remainingImages -= bytes.Length;
            images.Add(PresentationImage.Preview(image.ContentType, bytes));
        }
        var notes = part.NotesSlidePart?.NotesSlide?.Descendants<P.Shape>()
            .Where(shape => shape.Descendants<P.PlaceholderShape>().Any(ph => ph.Type?.Value == P.PlaceholderValues.Body))
            .SelectMany(shape => shape.Descendants<A.Paragraph>()).Select(Text) ?? [];
        var note = string.Join(Environment.NewLine, notes);
        remainingNotes -= note.Length;
        if (remainingNotes < 0) {
            throw new InvalidDataException("The speaker notes exceed the preview limit.");
        }

        var missing = summary.ImageCount - images.Count + charts.Unsupported;
        return new(lines.FirstOrDefault() ?? $"Slide {summary.Number}", lines.Skip(1).ToArray(), tables,
            charts.Series, [.. images], missing, note);
    }

    private static string Text(OpenXmlElement element) => string.Concat(element.Descendants<A.Text>().Select(text => text.Text));
}
