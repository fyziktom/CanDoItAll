using CanDoItAll.Components.Charts;

namespace CanDoItAll.Modules.Workbench.Pages.Components.ProjectStructure;

internal static class ProjectManagerSummaryChartOptions
{
    private static readonly CdaChartOptions Day = Create("HH:mm", "Hour");
    private static readonly CdaChartOptions Week = Create("dd MMM", "Day");
    private static readonly CdaChartOptions Month = Create("dd MMM", "Day");
    private static readonly CdaChartOptions Quarter = Create("dd MMM", "Day");
    private static readonly CdaChartOptions Year = Create("MMM", "Month");
    private static readonly CdaChartOptions All = Create("MMM yyyy", "Month");
    private static readonly CdaChartOptions ReportedDates = Create("yyyy-MM-dd", "Expense date", CdaChartAxisType.Category);

    public static CdaChartOptions ResolveExpenseOptions(
        ProjectManagerSummaryTimeRange range,
        IReadOnlyList<ProjectManagerExpensePoint>? points = null)
        => range switch
        {
            _ when points is { Count: >= 2 } && points[^1].Date.DayNumber - points[0].Date.DayNumber < 7 => ReportedDates,
            ProjectManagerSummaryTimeRange.Day => Day,
            ProjectManagerSummaryTimeRange.Week => Week,
            ProjectManagerSummaryTimeRange.Month => Month,
            ProjectManagerSummaryTimeRange.Quarter => Quarter,
            ProjectManagerSummaryTimeRange.Year => Year,
            ProjectManagerSummaryTimeRange.All => All,
            _ => throw new ArgumentOutOfRangeException(
                nameof(range),
                range,
                "The Manager Summary chart range is not supported.")
        };

    private static CdaChartOptions Create(
        string dateTimeLabelFormat,
        string xAxisTitle,
        CdaChartAxisType axisType = CdaChartAxisType.DateTime)
        => new()
        {
            Type = CdaChartType.Line,
            XAxisType = axisType,
            Unit = "USD",
            XAxisTitle = xAxisTitle,
            YAxisTitle = "USD",
            DateTimeLabelFormat = dateTimeLabelFormat,
            TooltipDateTimeFormat = "dd MMM yyyy HH:mm",
            ShowToolbar = false,
            EnableZoom = false,
            ShowLegend = true,
            ValuePrecision = 6,
            TooltipPrecision = 6,
            LegendPosition = CdaChartLegendPosition.Bottom,
            Palette = CdaChartPalette.Calm
        };
}
