using System.IO.Compression;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace CanDoItAll.Tools.Documents;

public sealed record PresentationSlide(string Title, string Body, string? ImagePath = null) {
    public string? Notes { get; init; }
}

public sealed record PresentationSlideSummary(int Number, string Text, int ImageCount);

public static class PresentationDocumentService {
    public const int MaxSlides = 100;
    public const int MaxFileBytes = 32 * 1024 * 1024;
    public const int MaxImageBytes = 8 * 1024 * 1024;
    public const int MaxNotesLength = 2000;
    private const int MaxExpandedBytes = 64 * 1024 * 1024;
    private const int MaxTextLength = 120_000;

    public static byte[] Create(IReadOnlyList<PresentationSlide> slides, IReadOnlyDictionary<string, byte[]> images) {
        try {
            return CreateCore(slides, images);
        } catch (XmlException exception) {
            throw new InvalidDataException("The slide text or SVG contains invalid XML.", exception);
        }
    }

    private static byte[] CreateCore(IReadOnlyList<PresentationSlide> slides, IReadOnlyDictionary<string, byte[]> images) {
        ArgumentNullException.ThrowIfNull(slides);
        ArgumentNullException.ThrowIfNull(images);
        if (slides.Count is < 1 or > MaxSlides) {
            throw new ArgumentException($"Supply 1 to {MaxSlides} slides.", nameof(slides));
        }

        using var output = new MemoryStream();
        using (var document = PresentationDocument.Create(output, PresentationDocumentType.Presentation)) {
            var presentation = document.AddPresentationPart();
            var ids = new P.SlideIdList();
            var layout = PresentationLayout.Initialize(presentation, ids);
            var imageBytes = 0;
            var textLength = 0;
            foreach (var slide in slides) {
                if (slide is null || string.IsNullOrWhiteSpace(slide.Title) || slide.Body is null) {
                    throw new ArgumentException("A title and body are required on every slide.", nameof(slides));
                }

                textLength = checked(textLength + slide.Title.Length + slide.Body.Length + (slide.Notes?.Length ?? 0) + 1);
                if (textLength > MaxTextLength || slide.Title.Length > 120 || slide.Body.Length > 2000 || slide.Notes?.Length > MaxNotesLength) {
                    throw new ArgumentException("Limit each slide to 120 title, 2000 body and 2000 notes characters, and the deck to 120000 characters.", nameof(slides));
                }

                var part = presentation.AddNewPart<SlidePart>();
                part.AddPart(layout);
                var content = PresentationLayout.CreateContent(part, XmlConvert.VerifyXmlChars(slide.Title), XmlConvert.VerifyXmlChars(slide.Body),
                    slide.ImagePath is not null, slides.Count > 1 && ids.ChildElements.Count == 0, ids.ChildElements.Count);
                if (slide.ImagePath is { } path) {
                    if (string.IsNullOrWhiteSpace(path) || !images.TryGetValue(path, out var data) || data is not { Length: > 0 and <= MaxImageBytes }) {
                        throw new ArgumentException("Each imagePath must reference a supplied PNG or SVG of at most 8 MiB.", nameof(images));
                    }

                    imageBytes += data.Length;
                    if (imageBytes > MaxFileBytes) {
                        throw new ArgumentException("The combined slide images exceed 32 MiB.", nameof(images));
                    }

                    content.ShapeTree!.Append(PresentationImage.CreatePicture(part, path, data));
                }

                part.Slide = new P.Slide(content, new P.ColorMapOverride(new A.MasterColorMapping()));
                if (!string.IsNullOrWhiteSpace(slide.Notes)) {
                    PresentationLayout.AddNotes(presentation, part, XmlConvert.VerifyXmlChars(slide.Notes));
                }
                ids.Append(new P.SlideId { Id = 256U + (uint)ids.ChildElements.Count, RelationshipId = presentation.GetIdOfPart(part) });
            }
        }

        if (output.Length > MaxFileBytes) {
            throw new InvalidDataException("The generated presentation exceeds 32 MiB.");
        }

        return output.ToArray();
    }

    public static IReadOnlyList<PresentationSlideSummary> Inspect(byte[] content) =>
        Read(content, static (summary, _, _) => summary);

    public static IReadOnlyList<PresentationSlidePreview> Preview(byte[] content) {
        var reader = new PresentationPreviewReader();
        return Read(content, reader.Read);
    }

    private static IReadOnlyList<T> Read<T>(byte[] content, Func<PresentationSlideSummary, SlidePart, PresentationChart.Data, T> project) {
        try {
            return InspectCore(content, project);
        } catch (Exception exception) when (exception is OpenXmlPackageException or FileFormatException or XmlException or UriFormatException) {
            throw new InvalidDataException("The PPTX package is invalid.", exception);
        }
    }

    private static IReadOnlyList<T> InspectCore<T>(byte[] content, Func<PresentationSlideSummary, SlidePart, PresentationChart.Data, T> project) {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length is 0 or > MaxFileBytes) {
            throw new InvalidDataException("Supply a nonempty PPTX of at most 32 MiB.");
        }

        using var input = new MemoryStream(content, writable: false);
        using (var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true)) {
            if (archive.Entries.Count > 4096 || archive.Entries.Sum(entry => entry.Length) > MaxExpandedBytes) {
                throw new InvalidDataException("The expanded PPTX exceeds 4096 entries or 64 MiB.");
            }
        }

        input.Position = 0;
        using var document = PresentationDocument.Open(input, false, new OpenSettings { MaxCharactersInPart = MaxExpandedBytes });
        var presentation = document.PresentationPart;
        if (document.DocumentType != PresentationDocumentType.Presentation || presentation?.Presentation?.SlideIdList is not { } ids) {
            throw new InvalidDataException("Expected a PPTX presentation with a slide list.");
        }

        var result = new List<T>();
        var textLength = 0;
        var seen = new HashSet<Uri>();
        foreach (var id in ids.Elements<P.SlideId>()) {
            if (result.Count >= MaxSlides || id.RelationshipId?.Value is not { } relationship ||
                !presentation.TryGetPartById(relationship, out var part) || part is not SlidePart { Slide: { } slide } slidePart || !seen.Add(slidePart.Uri)) {
                throw new InvalidDataException($"Expected at most {MaxSlides} valid slides.");
            }

            var paragraphs = slide.Descendants<A.Paragraph>()
                .Select(paragraph => string.Concat(paragraph.Descendants<A.Text>().Select(run => run.Text)));
            var charts = PresentationChart.Read(slidePart, slide);
            var text = string.Join('\n', paragraphs.Concat(charts.Lines()));
            textLength += text.Length;
            if (textLength > MaxTextLength) {
                throw new InvalidDataException($"Presentation exceeds {MaxTextLength} text characters.");
            }

            result.Add(project(new(result.Count + 1, text, slide.Descendants<P.Picture>().Count()), slidePart, charts));
        }

        return result;
    }
}
