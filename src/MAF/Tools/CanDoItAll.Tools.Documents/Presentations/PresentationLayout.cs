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
    private const string BodyColor = "2B475C";
    private const string Accent = "067D79";

    internal static SlideLayoutPart Initialize(PresentationPart presentation, P.SlideIdList ids) {
        var master = presentation.AddNewPart<SlideMasterPart>();
        var layout = master.AddNewPart<SlideLayoutPart>();
        layout.AddPart(master);
        master.AddNewPart<ThemePart>().Theme = CreateTheme();
        master.SlideMaster = new P.SlideMaster(
            new P.CommonSlideData(EmptyShapes()),
            new P.ColorMap {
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
            },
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

    internal static P.ShapeTree CreateShapes(string title, string body, bool hasImage) {
        var tree = EmptyShapes();
        var line = Rectangle(Margin, ContentTop - 200_000, Width - Margin * 2, 28_000);
        line.Append(new A.SolidFill(Color(Accent)));
        tree.Append(new P.Shape(ShapeName(2U, "Rule"), line));
        tree.Append(TextBox(3U, "Title", title, Margin / 2, Width - Margin * 2, ContentTop - Margin, title.Length > 64 ? 2400 : 3200, true));
        var width = (hasImage ? Width / 2 : Width) - Margin * 2;
        tree.Append(TextBox(4U, "Body", body, ContentTop, width, Height - ContentTop - Margin, 2000, false));
        return tree;
    }

    private static P.NonVisualShapeProperties ShapeName(uint id, string name) => new(
        new P.NonVisualDrawingProperties { Id = id, Name = name },
        new P.NonVisualShapeDrawingProperties(),
        new P.ApplicationNonVisualDrawingProperties());

    private static P.Shape TextBox(uint id, string name, string value, int y, int width, int height, int size, bool heading) {
        var text = new P.TextBody(
            new A.BodyProperties(new A.NormalAutoFit()) {
                LeftInset = 0,
                RightInset = 0,
                Anchor = heading ? A.TextAnchoringTypeValues.Center : A.TextAnchoringTypeValues.Top
            }, new A.ListStyle());
        foreach (var line in value.ReplaceLineEndings("\n").Split('\n')) {
            var properties = new A.RunProperties(
                new A.SolidFill(Color(heading ? HeadingColor : BodyColor)),
                new A.LatinFont { Typeface = heading ? "Aptos Display" : "Aptos" }) { FontSize = size, Bold = heading };
            text.Append(new A.Paragraph(new A.Run(properties, new A.Text(line))));
        }

        return new P.Shape(ShapeName(id, name), Rectangle(Margin, y, width, height), text);
    }
}
