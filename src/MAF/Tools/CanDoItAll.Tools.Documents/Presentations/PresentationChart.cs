using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using C = DocumentFormat.OpenXml.Drawing.Charts;
using P = DocumentFormat.OpenXml.Presentation;

namespace CanDoItAll.Tools.Documents;

internal static class PresentationChart {
    private const string Marker = "Chart: ";
    private const string WorkbookType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const string ChartUri = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private const uint CategoryAxisId = 1;
    private const uint ValueAxisId = 2;

    internal static bool TryCreate(SlidePart part, string[] lines, bool hasImage, [NotNullWhen(true)] out P.GraphicFrame? frame) {
        frame = null;
        if (lines.Length < 2 || !lines[0].StartsWith(Marker, StringComparison.Ordinal) || !lines.Skip(1).Any(line => line.Contains('|'))) {
            return false;
        }

        var measure = lines[0][Marker.Length..].Trim();
        if (hasImage || measure.Length is 0 or > 56 || lines.Length is < 3 or > 6) {
            throw new ArgumentException("Supply one chart without an image, a short measure and two to five values.");
        }

        var chart = part.AddNewPart<ChartPart>();
        var workbook = chart.AddEmbeddedPackagePart(WorkbookType);
        var series = CreateSeries(measure, lines[1..], workbook);
        var bars = new C.BarChart(
            new C.BarDirection { Val = C.BarDirectionValues.Bar },
            new C.BarGrouping { Val = C.BarGroupingValues.Clustered },
            series,
            new C.DataLabels(
                new C.DataLabelPosition { Val = C.DataLabelPositionValues.OutsideEnd },
                new C.ShowLegendKey { Val = false },
                new C.ShowValue { Val = true },
                new C.ShowCategoryName { Val = false },
                new C.ShowSeriesName { Val = false },
                new C.ShowPercent { Val = false }),
            new C.GapWidth { Val = 85 },
            new C.AxisId { Val = CategoryAxisId }, new C.AxisId { Val = ValueAxisId });
        var labels = new C.CategoryAxis(
            new C.AxisId { Val = CategoryAxisId },
            new C.Scaling(new C.Orientation { Val = C.OrientationValues.MaxMin }),
            new C.Delete { Val = false },
            new C.AxisPosition { Val = C.AxisPositionValues.Left },
            new C.MajorTickMark { Val = C.TickMarkValues.None },
            new C.MinorTickMark { Val = C.TickMarkValues.None },
            new C.TickLabelPosition { Val = C.TickLabelPositionValues.Low },
            new C.CrossingAxis { Val = ValueAxisId });
        var values = new C.ValueAxis(
            new C.AxisId { Val = ValueAxisId },
            new C.Scaling(new C.Orientation { Val = C.OrientationValues.MinMax }),
            new C.Delete { Val = true },
            new C.AxisPosition { Val = C.AxisPositionValues.Bottom },
            new C.CrossingAxis { Val = CategoryAxisId });

        chart.ChartSpace = new C.ChartSpace(
            new C.Chart(new C.Title(new C.ChartText(series.SeriesText!.StringReference!.CloneNode(true)), new C.Overlay { Val = false }),
                new C.PlotArea(bars, labels, values)),
            new C.ChartShapeProperties(new A.NoFill(), new A.Outline(new A.NoFill())),
            new C.TextProperties(new A.BodyProperties(), new A.ListStyle(),
                new A.Paragraph(new A.ParagraphProperties(new A.DefaultRunProperties { FontSize = 1700 }))),
            new C.ExternalData(new C.AutoUpdate { Val = false }) { Id = chart.GetIdOfPart(workbook) });
        frame = PresentationLayout.Graphic(measure, new A.GraphicData(new C.ChartReference { Id = part.GetIdOfPart(chart) }) { Uri = ChartUri });
        return true;
    }

    internal sealed record Data(PresentationSeries[] Series, int Unsupported) {
        internal IEnumerable<string> Lines() {
            foreach (var series in Series) {
                if (series.Name.Length > 0) {
                    yield return series.Name;
                }
                foreach (var item in series.Items) {
                    yield return $"{item.Label} | {item.SourceValue}";
                }
            }
        }
    }

    internal static Data Read(SlidePart part, P.Slide slide) {
        var result = new List<PresentationSeries>();
        var unsupported = 0;
        var ids = slide.Descendants<C.ChartReference>().Select(reference => reference.Id?.Value);
        foreach (var id in ids.Distinct(StringComparer.Ordinal)) {
            if (id is null || !part.TryGetPartById(id, out var resource) || resource is not ChartPart { ChartSpace: { } chart } ||
                !chart.Descendants<C.BarChartSeries>().Any()) {
                unsupported++;
                continue;
            }
            foreach (var series in chart.Descendants<C.BarChartSeries>()) {
                var labels = series.GetFirstChild<C.CategoryAxisData>()?.Descendants<C.StringPoint>().ToArray() ?? [];
                var values = series.GetFirstChild<C.Values>()?.Descendants<C.NumericPoint>().ToArray() ?? [];
                var items = new List<PresentationPoint>();
                foreach (var (name, value) in labels.Zip(values)) {
                    if (name.Index?.Value is not { } index || index != value.Index?.Value || name.NumericValue is not { } label ||
                        value.NumericValue is not { } number || !double.TryParse(number.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) ||
                        !double.IsFinite(amount)) {
                        break;
                    }
                    items.Add(new(label.Text, amount, number.Text));
                }
                if (items.Count == 0 || items.Count != labels.Length || items.Count != values.Length) {
                    unsupported++;
                    continue;
                }
                result.Add(new(series.SeriesText?.Descendants<C.NumericValue>().FirstOrDefault()?.Text ?? "", items));
            }
        }
        return new([.. result], unsupported);
    }

    private static C.BarChartSeries CreateSeries(string measure, string[] rows, EmbeddedPackagePart workbook) {
        var count = (uint)rows.Length;
        var names = new C.StringCache(new C.PointCount { Val = count });
        var values = new C.NumberingCache(new C.FormatCode("General"), new C.PointCount { Val = count });
        using var data = new XLWorkbook();
        var sheet = data.AddWorksheet("Data");
        sheet.Cell(1, 2).Value = WorkbookLabel(measure);
        foreach (var (index, line) in rows.Index()) {
            var fields = line.Split('|', StringSplitOptions.TrimEntries);
            if (fields.Length != 2 || fields[0].Length is 0 or > 32 || fields[1].Length > 17 || fields[1].Count(char.IsAsciiDigit) > 15 ||
                !decimal.TryParse(fields[1], NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)) {
                throw new ArgumentException("Each chart row needs a short label, a pipe, and an unformatted decimal value.");
            }

            sheet.Cell(index + 2, 1).Value = WorkbookLabel(fields[0]);
            sheet.Cell(index + 2, 2).Value = number;
            names.Append(new C.StringPoint(new C.NumericValue(fields[0])) { Index = (uint)index });
            values.Append(new C.NumericPoint(new C.NumericValue(number.ToString(CultureInfo.InvariantCulture))) { Index = (uint)index });
        }

        using var stream = new MemoryStream();
        data.SaveAs(stream);
        stream.Position = 0;
        workbook.FeedData(stream);
        var name = new C.StringReference(new C.Formula("Data!$B$1"),
            new C.StringCache(new C.PointCount { Val = 1 }, new C.StringPoint(new C.NumericValue(measure)) { Index = 0 }));
        return new C.BarChartSeries(
            new C.Index { Val = 0 }, new C.Order { Val = 0 }, new C.SeriesText(name),
            new C.ChartShapeProperties(PresentationLayout.Fill(A.SchemeColorValues.Accent1)),
            new C.InvertIfNegative { Val = false },
            new C.CategoryAxisData(new C.StringReference(new C.Formula(FormattableString.Invariant($"Data!$A$2:$A${count + 1}")), names)),
            new C.Values(new C.NumberReference(new C.Formula(FormattableString.Invariant($"Data!$B$2:$B${count + 1}")), values)));
    }

    // ClosedXML consumes a leading apostrophe as Excel's quote prefix.
    private static string WorkbookLabel(string label) => label.StartsWith('\'') ? "'" + label : label;
}
