using System.Globalization;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace CanDoItAll.Tools.Documents;

internal static class PresentationLayout {
    internal const int Width = 12_192_000;
    internal const int Height = 6_858_000;
    internal const int Margin = 600_000;
    internal const int ContentTop = 1_950_000;
    private const string HeadingColor = "123154";
    private const string Accent = "067D79";

    internal static SlideLayoutPart Initialize(PresentationPart presentation, P.SlideIdList ids) {
        var master = presentation.AddNewPart<SlideMasterPart>();
        var layout = master.AddNewPart<SlideLayoutPart>();
        layout.AddPart(master);
        master.AddNewPart<ThemePart>().Theme = CreateTheme();
        master.SlideMaster = new P.SlideMaster(
            new P.CommonSlideData(EmptyShapes()),
            CreateColorMap(),
            new P.SlideLayoutIdList(new P.SlideLayoutId { Id = 2_147_483_649U, RelationshipId = master.GetIdOfPart(layout) }));
        layout.SlideLayout = new P.SlideLayout(
            new P.CommonSlideData(EmptyShapes()) { Name = "Blank" },
            new P.ColorMapOverride(new A.MasterColorMapping())) { Type = P.SlideLayoutValues.Blank, Preserve = true };
        presentation.Presentation = new P.Presentation(
            new P.SlideMasterIdList(new P.SlideMasterId { Id = 2_147_483_648U, RelationshipId = presentation.GetIdOfPart(master) }),
            ids,
            new P.SlideSize { Cx = Width, Cy = Height },
            new P.NotesSize { Cx = Height, Cy = 9_144_000 });
        return layout;
    }

    private static P.ColorMap CreateColorMap() => new P.ColorMap {
        Background1 = A.ColorSchemeIndexValues.Light1,
        Background2 = A.ColorSchemeIndexValues.Light2,
        Text1 = A.ColorSchemeIndexValues.Dark1,
        Text2 = A.ColorSchemeIndexValues.Dark2,
        Accent1 = A.ColorSchemeIndexValues.Accent1,
        Accent2 = A.ColorSchemeIndexValues.Accent2,
        Accent3 = A.ColorSchemeIndexValues.Accent3,
        Accent4 = A.ColorSchemeIndexValues.Accent4,
        Accent5 = A.ColorSchemeIndexValues.Accent5,
        Accent6 = A.ColorSchemeIndexValues.Accent6,
        Hyperlink = A.ColorSchemeIndexValues.Hyperlink,
        FollowedHyperlink = A.ColorSchemeIndexValues.FollowedHyperlink
    };

    private static A.Theme CreateTheme() {
        var colors = new A.ColorScheme(
            new A.Dark1Color(Color("000000")), new A.Light1Color(Color("FFFFFF")),
            new A.Dark2Color(Color(HeadingColor)), new A.Light2Color(Color("F2F7F8")),
            new A.Accent1Color(Color(Accent)), new A.Accent2Color(Color("3066B4")),
            new A.Accent3Color(Color("CD6231")), new A.Accent4Color(Color("8172B3")),
            new A.Accent5Color(Color("E5A82B")), new A.Accent6Color(Color("679F51")),
            new A.Hyperlink(Color("1257A5")), new A.FollowedHyperlinkColor(Color("683B97"))) { Name = "Workspace" };
        var fonts = new A.FontScheme(
            new A.MajorFont(new A.LatinFont { Typeface = "Aptos Display" }, new A.EastAsianFont { Typeface = "" }, new A.ComplexScriptFont { Typeface = "" }),
            new A.MinorFont(new A.LatinFont { Typeface = "Aptos" }, new A.EastAsianFont { Typeface = "" }, new A.ComplexScriptFont { Typeface = "" })) { Name = "Workspace" };
        var styles = new A.FormatScheme(
            new A.FillStyleList(Fill(), Fill(), Fill()),
            new A.LineStyleList(new A.Outline(Fill()), new A.Outline(Fill()), new A.Outline(Fill())),
            new A.EffectStyleList(new A.EffectStyle(new A.EffectList()), new A.EffectStyle(new A.EffectList()), new A.EffectStyle(new A.EffectList())),
            new A.BackgroundFillStyleList(Fill(), Fill(), Fill())) { Name = "Workspace" };
        return new A.Theme(new A.ThemeElements(colors, fonts, styles)) { Name = "Workspace" };

        static A.SolidFill Fill() => new(new A.SchemeColor { Val = A.SchemeColorValues.PhColor });
    }

    private static A.RgbColorModelHex Color(string rgb) => new() { Val = rgb };

    private static P.ShapeTree EmptyShapes() => new(
        new P.NonVisualGroupShapeProperties(new P.NonVisualDrawingProperties { Id = 1U, Name = "" }, new P.NonVisualGroupShapeDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
        new P.GroupShapeProperties());

    internal static P.ShapeProperties Rectangle(long x, long y, long width, long height) => new(
        new A.Transform2D(new A.Offset { X = x, Y = y }, new A.Extents { Cx = width, Cy = height }),
        new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle });

    private const int ContentWidth = Width - 2 * Margin;
    private const int ContentHeight = Height - ContentTop - Margin;

    internal static P.CommonSlideData CreateContent(SlidePart part, string title, string body, bool hasImage, bool first, int index) {
        var tree = EmptyShapes();
        var lines = body.ReplaceLineEndings("\n").Split('\n');
        var cover = first && !hasImage && title.Length <= 70 && body.Length <= 180 &&
            lines.Length <= 2 && lines.All(line => !IsBullet(line) && !line.StartsWith('|') && !line.StartsWith("1. ", StringComparison.Ordinal));
        if (cover) {
            tree.Append(TextBox(3U, "Title", [title], 500_000, ContentWidth, 2_700_000, title.Length <= 40 ? 5400 : 4400,
                A.SchemeColorValues.Light1, A.TextAnchoringTypeValues.Bottom, true));
            tree.Append(TextBox(4U, "Subtitle", lines, 3_550_000, ContentWidth, 2_600_000, 2600,
                A.SchemeColorValues.Light2, A.TextAnchoringTypeValues.Top));
            var background = new P.Background(new P.BackgroundProperties(Fill(A.SchemeColorValues.Dark2), new A.EffectList()));
            return new P.CommonSlideData(background, tree);
        }

        tree.Append(TextBox(3U, "Title", [title], 160_000, ContentWidth, 1_450_000, title.Length > 75 ? 2700 : 3400,
            A.SchemeColorValues.Dark2, A.TextAnchoringTypeValues.Center, true));
        if (PresentationChart.TryCreate(part, lines, hasImage, out var chart)) {
            tree.Append(chart);
        } else if (PresentationTable.TryCreate(lines, ContentWidth, ContentHeight, hasImage, out var table)) {
            tree.Append(table);
        } else if (!hasImage && lines.Length == 1 && body.Length is > 0 and <= 150 && !IsBullet(body)) {
            tree.Append(TextBox(4U, "Takeaway", lines, ContentTop, ContentWidth * 4 / 5, ContentHeight, 3600,
                A.SchemeColorValues.Accent1, A.TextAnchoringTypeValues.Center, true));
        } else if (!hasImage && lines.Length is >= 2 and <= 4 &&
            lines.All(line => line.Length is >= 2 and <= 110 && !line.StartsWith('|') && !char.IsDigit(line[0]))) {
            AppendHighlights(tree, lines, index);
        } else {
            var width = (hasImage ? Width / 2 : Width) - Margin * 2;
            var size = body.Length > (hasImage ? 190 : 360) || lines.Length > 5 ? 1900 : 2400;
            tree.Append(TextBox(4U, "Body", lines, ContentTop, width, ContentHeight, size,
                A.SchemeColorValues.Dark2, A.TextAnchoringTypeValues.Top));
        }

        return new P.CommonSlideData(tree);
    }

    private static void AppendHighlights(P.ShapeTree tree, string[] lines, int index) {
        const int gap = 220_000;
        const int half = (ContentWidth - gap) / 2;
        const int row = (ContentHeight - gap) / 2;
        var size = lines.Max(line => line.Length) <= 42 ? 2800 : 2300;
        if (lines.Length == 3 && index % 3 == 1) {
            Add(0, Margin, ContentTop, half, ContentHeight);
            Add(1, Margin + half + gap, ContentTop, half, row);
            Add(2, Margin + half + gap, ContentTop + row + gap, half, row);
        } else if (lines.Length <= 3 && index % 3 == 2) {
            var height = (ContentHeight + gap) / lines.Length - gap;
            for (var i = 0; i < lines.Length; i++) {
                Add(i, Margin, ContentTop + i * (height + gap), ContentWidth, height);
            }
        } else {
            var columns = lines.Length == 3 ? 3 : 2;
            var width = (ContentWidth + gap) / columns - gap;
            var height = lines.Length == 4 ? row : ContentHeight;
            for (var i = 0; i < lines.Length; i++) {
                Add(i, Margin + i % columns * (width + gap), ContentTop + i / columns * (height + gap), width, height);
            }
        }

        void Add(int i, int x, int y, int width, int height) {
            var accent = i == 0 && !IsBullet(lines[i]);
            var color = accent ? A.SchemeColorValues.Light1 : A.SchemeColorValues.Dark2;
            var shape = TextBox(4U + (uint)i, $"Point {i + 1}", [lines[i]], y, width, height, size,
                color, A.TextAnchoringTypeValues.Center, x: x, inset: 220_000);
            var fill = width == ContentWidth ? A.SchemeColorValues.Dark2 : A.SchemeColorValues.Accent1;
            shape.ShapeProperties!.Append(Fill(accent ? fill : A.SchemeColorValues.Light2));
            tree.Append(shape);
        }
    }

    internal static P.GraphicFrame Graphic(string name, A.GraphicData data, int height = ContentHeight) => new(
        new P.NonVisualGraphicFrameProperties(
            new P.NonVisualDrawingProperties { Id = 4U, Name = name },
            new P.NonVisualGraphicFrameDrawingProperties(),
            new P.ApplicationNonVisualDrawingProperties()),
        new P.Transform(
            new A.Offset { X = Margin, Y = ContentTop },
            new A.Extents { Cx = ContentWidth, Cy = height }),
        new A.Graphic(data));

    private static P.NonVisualShapeProperties ShapeName(uint id, string name) => new(
        new P.NonVisualDrawingProperties { Id = id, Name = name },
        new P.NonVisualShapeDrawingProperties { TextBox = true },
        new P.ApplicationNonVisualDrawingProperties());

    private static P.Shape TextBox(uint id, string name, string[] lines, int y, int width, int height, int size,
        A.SchemeColorValues color, A.TextAnchoringTypeValues anchor, bool heading = false, int x = Margin, int inset = 0) {
        const int listIndent = 500_000;
        var spacing = lines.Length switch {
            1 or > 10 => 0,
            > 5 => 550,
            _ => 1350
        };
        var numbered = !heading && lines.Length > 1 && lines.Index().All(item =>
            item.Item.StartsWith(FormattableString.Invariant($"{item.Index + 1}. "), StringComparison.Ordinal));
        var isList = !heading && (numbered || lines.Any(IsBullet));
        size = FitText(lines, size, width - 2 * inset - (isList ? listIndent : 0), height - 2 * inset, spacing);
        var text = new P.TextBody(
            new A.BodyProperties(new A.NormalAutoFit()) {
                LeftInset = inset,
                RightInset = inset,
                TopInset = inset,
                BottomInset = inset,
                Anchor = anchor
            }, new A.ListStyle());
        foreach (var line in lines) {
            var paragraph = new A.ParagraphProperties();
            var value = line;
            if (spacing > 0) {
                paragraph.Append(new A.SpaceAfter(new A.SpacingPoints { Val = spacing }));
            }
            if (!heading && (IsBullet(line) || numbered)) {
                paragraph.LeftMargin = listIndent;
                paragraph.Indent = -465_000;
                paragraph.Append(new A.BulletColor(new A.SchemeColor { Val = A.SchemeColorValues.Accent1 }));
                if (numbered) {
                    paragraph.Append(new A.AutoNumberedBullet { Type = A.TextAutoNumberSchemeValues.ArabicPeriod });
                    value = line[(line.IndexOf('.') + 2)..];
                } else {
                    paragraph.Append(new A.CharacterBullet { Char = "•" });
                    value = line[2..];
                }
            }
            text.Append(new A.Paragraph(paragraph, Run(value, size, color, heading)));
        }

        return new P.Shape(ShapeName(id, name), Rectangle(x, y, width, height), text);
    }

    private static int FitText(string[] lines, int size, int width, int height, int spacing) {
        // PowerPoint may defer autofit until editing. Reserve wrap space for wide glyphs before the first render.
        const int emusPerHundredthPoint = 127;
        var lineWidths = lines.Select(line => line.Sum(c => char.GetUnicodeCategory(c) switch {
            UnicodeCategory.OtherLetter or UnicodeCategory.OtherSymbol or UnicodeCategory.Surrogate => 1.0,
            UnicodeCategory.SpaceSeparator => 0.3,
            UnicodeCategory.UppercaseLetter => 0.72,
            _ => 0.56
        })).ToArray();
        var usableWidth = width * 0.9 / emusPerHundredthPoint;
        var usableHeight = height / emusPerHundredthPoint - spacing * (lines.Length - 1);
        for (; size >= 1000; size -= 100) {
            var rows = lineWidths.Sum(em => Math.Max(1, Math.Ceiling(em * size / usableWidth)));
            if (rows * size * 1.2 <= usableHeight) {
                return size;
            }
        }
        throw new ArgumentException("Split dense text across more slides or move details to speaker notes.");
    }

    private static bool IsBullet(string line) => line is ['-' or '*' or '•', ' ', _, ..];

    internal static A.SolidFill Fill(A.SchemeColorValues color) => new(new A.SchemeColor { Val = color });

    internal static A.Run Run(string value, int size, A.SchemeColorValues color, bool bold) => new(
        new A.RunProperties(Fill(color), new A.LatinFont { Typeface = bold ? "+mj-lt" : "+mn-lt" }) { FontSize = size, Bold = bold },
        new A.Text(value));

    internal static void AddNotes(PresentationPart presentation, SlidePart slide, string notes) {
        var master = presentation.NotesMasterPart;
        if (master is null) {
            master = presentation.AddNewPart<NotesMasterPart>();
            master.AddNewPart<ThemePart>().Theme = CreateTheme();
            var placeholders = EmptyShapes();
            placeholders.Append(NotesPlaceholder(2U, "Slide", P.PlaceholderValues.SlideImage, 400_000, 3_420_000));
            placeholders.Append(NotesPlaceholder(3U, "Notes", P.PlaceholderValues.Body, 4_100_000, 4_500_000));
            master.NotesMaster = new P.NotesMaster(new P.CommonSlideData(placeholders), CreateColorMap());
            presentation.Presentation!.NotesMasterIdList = new P.NotesMasterIdList(
                new P.NotesMasterId { Id = presentation.GetIdOfPart(master) });
        }

        var part = slide.AddNewPart<NotesSlidePart>();
        part.AddPart(master);
        part.AddPart(slide);
        var shapes = EmptyShapes();
        shapes.Append(NotesPlaceholder(2U, "Slide", P.PlaceholderValues.SlideImage, 400_000, 3_420_000));
        var body = NotesPlaceholder(3U, "Notes", P.PlaceholderValues.Body, 4_100_000, 4_500_000);
        var text = new P.TextBody(new A.BodyProperties(), new A.ListStyle());
        foreach (var line in notes.ReplaceLineEndings("\n").Split('\n')) {
            text.Append(new A.Paragraph(new A.Run(new A.Text(line))));
        }
        body.Append(text);
        shapes.Append(body);
        part.NotesSlide = new P.NotesSlide(new P.CommonSlideData(shapes), new P.ColorMapOverride(new A.MasterColorMapping()));
    }

    private static P.Shape NotesPlaceholder(uint id, string name, P.PlaceholderValues type, int top, int height) => new(
        new P.NonVisualShapeProperties(
            new P.NonVisualDrawingProperties { Id = id, Name = name },
            new P.NonVisualShapeDrawingProperties(),
            new P.ApplicationNonVisualDrawingProperties(new P.PlaceholderShape { Type = type, Index = id - 1 })),
        Rectangle(390_000, top, 6_080_000, height));
}
