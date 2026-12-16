using System.Diagnostics.CodeAnalysis;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace CanDoItAll.Tools.Documents;

internal static class PresentationTable {
    private const string TableUri = "http://schemas.openxmlformats.org/drawingml/2006/table";

    internal static bool TryCreate(string[] lines, int width, int height, bool hasImage, [NotNullWhen(true)] out P.GraphicFrame? frame) {
        frame = null;
        if (lines.Length < 2 || !lines.All(line => line.Trim() is ['|', .., '|'])) {
            return false;
        }

        var rows = lines.Select(line => line.Trim()[1..^1].Split('|', StringSplitOptions.TrimEntries)).ToList();
        var columns = rows[0].Length;
        if (rows[1].Length == columns && rows[1].All(value => value.Trim(':') is { Length: >= 3 } rule && rule.All(c => c == '-'))) {
            rows.RemoveAt(1);
        }
        if (hasImage || columns is < 2 or > 4 || rows.Count is < 2 or > 6 ||
            rows.Any(row => row.Length != columns || row.Any(value => value.Length > 40))) {
            throw new ArgumentException("Use a table without an image, 2 to 4 columns, a heading row and 1 to 5 data rows. Keep each cell within 40 characters.");
        }

        var grid = new A.TableGrid();
        var columnWidth = width / columns;
        for (var i = 0; i < columns; i++) {
            grid.Append(new A.GridColumn { Width = columnWidth });
        }
        var table = new A.Table(new A.TableProperties { FirstRow = true, BandRow = true }, grid);
        var rowHeight = Math.Min(height / rows.Count, 1_000_000);
        var fontSize = columns == 4 || rows.Count > 4 ? 1600 : 1900;
        foreach (var (index, row) in rows.Index()) {
            var tableRow = new A.TableRow { Height = rowHeight };
            foreach (var value in row) {
                tableRow.Append(Cell(index, value, fontSize));
            }
            table.Append(tableRow);
        }

        frame = PresentationLayout.Graphic("Comparison", new A.GraphicData(table) { Uri = TableUri }, rowHeight * rows.Count);
        return true;
    }

    private static A.TableCell Cell(int row, string value, int size) {
        var background = row == 0 ? A.SchemeColorValues.Accent1 :
            row % 2 == 1 ? A.SchemeColorValues.Light2 : A.SchemeColorValues.Light1;
        var color = row == 0 ? A.SchemeColorValues.Light1 : A.SchemeColorValues.Dark2;
        return new A.TableCell(
            new A.TextBody(new A.BodyProperties(), new A.ListStyle(),
                new A.Paragraph(PresentationLayout.Run(value, size, color, row == 0))),
            new A.TableCellProperties(
                new A.LeftBorderLineProperties(new A.NoFill()),
                new A.RightBorderLineProperties(new A.NoFill()),
                new A.TopBorderLineProperties(new A.NoFill()),
                new A.BottomBorderLineProperties(new A.NoFill()),
                PresentationLayout.Fill(background)) {
                LeftMargin = 130_000,
                RightMargin = 130_000,
                TopMargin = 45_000,
                BottomMargin = 45_000,
                Anchor = A.TextAnchoringTypeValues.Center
            });
    }
}
