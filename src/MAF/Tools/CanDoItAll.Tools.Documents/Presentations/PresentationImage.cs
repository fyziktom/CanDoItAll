using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Office2019.Drawing.SVG;
using DocumentFormat.OpenXml.Packaging;
using SkiaSharp;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace CanDoItAll.Tools.Documents;

internal static class PresentationImage {
    private const string SvgBlipExtension = "{96DAC541-7B7A-43D3-8B79-37D633B846F1}";
    private const string SvgNamespace = "http://www.w3.org/2000/svg";

    internal static P.Picture CreatePicture(SlidePart slide, string imagePath, byte[] bytes) {
        var extension = Path.GetExtension(imagePath);
        var svg = extension.Equals(".svg", StringComparison.OrdinalIgnoreCase);
        var ratio = svg ? SvgAspectRatio(bytes)
            : extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ? RasterAspectRatio(bytes, SKEncodedImageFormat.Png)
            : throw new InvalidDataException("Only PNG and SVG images are supported.");

        var image = slide.AddImagePart(svg ? ImagePartType.Svg : ImagePartType.Png);
        using var input = new MemoryStream(bytes, writable: false);
        image.FeedData(input);
        var id = slide.GetIdOfPart(image);
        var blip = new A.Blip { Embed = id };
        if (svg) {
            blip.Append(new A.BlipExtensionList(new A.BlipExtension(new SVGBlip { Embed = id }) { Uri = SvgBlipExtension }));
        }

        const int left = PresentationLayout.Width / 2;
        const int top = PresentationLayout.ContentTop;
        const int availableWidth = PresentationLayout.Width - left - PresentationLayout.Margin;
        const int availableHeight = PresentationLayout.Height - top - PresentationLayout.Margin;
        var width = (int)Math.Min(availableWidth, availableHeight * ratio);
        var height = (int)Math.Min(availableHeight, availableWidth / ratio);
        if (width <= 0 || height <= 0) {
            throw new InvalidDataException("The image aspect ratio cannot be represented on this slide.");
        }

        return new P.Picture(
            new P.NonVisualPictureProperties(
                new P.NonVisualDrawingProperties { Id = 5U, Name = "Illustration" },
                new P.NonVisualPictureDrawingProperties(new A.PictureLocks { NoChangeAspect = true }),
                new P.ApplicationNonVisualDrawingProperties()),
            new P.BlipFill(blip, new A.Stretch(new A.FillRectangle())),
            PresentationLayout.Rectangle(left + (availableWidth - width) / 2, top + (availableHeight - height) / 2, width, height));
    }

    internal static string Preview(string mediaType, byte[] bytes) {
        if (mediaType == "image/svg+xml") {
            SvgAspectRatio(bytes);
        } else {
            RasterAspectRatio(bytes, mediaType == "image/png" ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg);
        }
        return $"data:{mediaType};base64,{Convert.ToBase64String(bytes)}";
    }

    private static double RasterAspectRatio(byte[] bytes, SKEncodedImageFormat format) {
        using var input = new MemoryStream(bytes, writable: false);
        using var codec = SKCodec.Create(input);
        if (codec?.EncodedFormat != format || codec.Info.Width is <= 0 or > 8192 ||
            codec.Info.Height is <= 0 or > 8192 || (long)codec.Info.Width * codec.Info.Height > 16_777_216) {
            throw new InvalidDataException("Expected a valid raster image of at most 16 megapixels and 8192 pixels per side.");
        }

        using var bitmap = new SKBitmap(codec.Info);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success) {
            throw new InvalidDataException("The raster image is incomplete or invalid.");
        }

        return (double)codec.Info.Width / codec.Info.Height;
    }

    private static double SvgAspectRatio(byte[] bytes) {
        using var input = new MemoryStream(bytes, writable: false);
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_048_576 });
        var document = XDocument.Load(reader);
        var root = document.Root;
        if (root?.Name != XName.Get("svg", SvgNamespace) || document.DescendantNodes().OfType<XProcessingInstruction>().Any()) {
            throw new InvalidDataException("Expected a standalone SVG image.");
        }

        foreach (var node in root.DescendantsAndSelf()) {
            if (node.Name.NamespaceName != SvgNamespace || node.Name.LocalName is not (
                "svg" or "g" or "title" or "desc" or "text" or "tspan" or "path" or "rect" or "circle" or
                "ellipse" or "line" or "polygon" or "polyline" or "defs" or "clipPath" or "linearGradient" or "radialGradient" or "stop") ||
                node.Attributes().Any(IsUnsafeAttribute)) {
                throw new InvalidDataException("Use a static SVG with basic shapes, inline attributes and no external references.");
            }
        }

        var viewBox = root.Attribute("viewBox")?.Value.Split([' ', '\t', '\n', ','], StringSplitOptions.RemoveEmptyEntries);
        return viewBox is { Length: 4 }
            ? Dimension(viewBox[2]) / Dimension(viewBox[3])
            : Dimension(root.Attribute("width")?.Value) / Dimension(root.Attribute("height")?.Value);

        static double Dimension(string? value) {
            if (value?.EndsWith("px", StringComparison.Ordinal) == true) {
                value = value[..^2];
            }

            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number is > 0 and <= 1_000_000
                ? number : throw new InvalidDataException("Specify a positive SVG viewBox or numeric width and height.");
        }
    }

    private static bool IsUnsafeAttribute(XAttribute attribute) {
        if (attribute.IsNamespaceDeclaration) {
            return false;
        }

        var name = attribute.Name.LocalName;
        var value = attribute.Value.Trim();
        if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase) || name is "href" or "src" or "base" ||
            value.Contains('\\') || value.Contains('@') || value.Contains("/*", StringComparison.Ordinal)) {
            return true;
        }

        return value.Contains("url", StringComparison.OrdinalIgnoreCase) &&
            !(value.StartsWith("url(#", StringComparison.Ordinal) && value.EndsWith(')') && value.IndexOf(')') == value.Length - 1);
    }
}
