using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Models;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;

namespace ItilReportBuilder.App.Charts;

/// <summary>
/// Builds the on-screen charts with OxyPlot. Colours, line weights and the "one axis, legend only
/// when there is more than one series" rule match the SVG charts used in the exported reports.
/// </summary>
public static class PlotFactory
{
    private static readonly OxyColor Series1 = OxyColor.Parse("#257DE0");
    private static readonly OxyColor Series2 = OxyColor.Parse("#F47230");
    private static readonly OxyColor Ink = OxyColor.Parse("#191919");
    private static readonly OxyColor Ink2 = OxyColor.Parse("#666666");
    private static readonly OxyColor Grid = OxyColor.Parse("#E6E6E6");
    private static readonly OxyColor TargetLine = OxyColor.Parse("#191919");

    private static PlotModel NewModel() => new()
    {
        PlotAreaBorderThickness = new OxyThickness(0),
        TextColor = Ink2,
        TitleColor = Ink,
        DefaultFont = "Segoe UI",
        DefaultFontSize = 11,
        Padding = new OxyThickness(4, 8, 12, 4),
    };

    private static LinearAxis ValueAxis(AxisPosition position, string? title = null, double? max = null) => new()
    {
        Position = position,
        Minimum = 0,
        Maximum = max ?? double.NaN,
        MinimumPadding = 0,
        MaximumPadding = 0.08,
        MajorGridlineStyle = LineStyle.Solid,
        MajorGridlineColor = Grid,
        AxislineStyle = LineStyle.None,
        TicklineColor = OxyColors.Transparent,
        Title = title,
        TitleFontSize = 11,
        IsZoomEnabled = false,
        IsPanEnabled = false,
    };

    private static DateTimeAxis TimeAxis(string granularity) => new()
    {
        Position = AxisPosition.Bottom,
        StringFormat = granularity == "Monthly" ? "MMM yyyy" : "d MMM",
        AxislineStyle = LineStyle.Solid,
        AxislineColor = OxyColor.Parse("#BBBBBB"),
        TicklineColor = OxyColor.Parse("#BBBBBB"),
        MajorGridlineStyle = LineStyle.None,
        IsZoomEnabled = false,
        IsPanEnabled = false,
    };

    private static LineSeries Line(string title, OxyColor color, string trackerValue) => new()
    {
        Title = title,
        Color = color,
        StrokeThickness = 2,
        MarkerType = MarkerType.None,
        CanTrackerInterpolatePoints = false,
        TrackerFormatString = "{0}\n{2:d MMM yyyy}\n" + trackerValue,
    };

    private static void AddLegend(PlotModel model) => model.Legends.Add(new Legend
    {
        LegendPosition = LegendPosition.TopLeft,
        LegendPlacement = LegendPlacement.Outside,
        LegendOrientation = LegendOrientation.Horizontal,
        LegendTextColor = Ink,
        LegendBorderThickness = 0,
        LegendSymbolLength = 16,
    });

    /// <summary>Tickets opened and resolved per period: two series, so it carries a legend.</summary>
    public static PlotModel Volume(KpiReport report)
    {
        var model = NewModel();
        model.Axes.Add(TimeAxis(report.TrendGranularity));
        model.Axes.Add(ValueAxis(AxisPosition.Left, "Tickets"));
        var opened = Line("Opened", Series1, "{4:#,0} opened");
        var resolved = Line("Resolved", Series2, "{4:#,0} resolved");
        foreach (var p in report.Trend)
        {
            opened.Points.Add(DateTimeAxis.CreateDataPoint(p.Start, p.Opened));
            resolved.Points.Add(DateTimeAxis.CreateDataPoint(p.Start, p.Resolved));
        }
        model.Series.Add(opened);
        model.Series.Add(resolved);
        AddLegend(model);
        return model;
    }

    /// <summary>Open tickets at the end of each period: one series, no legend.</summary>
    public static PlotModel Backlog(KpiReport report)
    {
        var model = NewModel();
        model.Axes.Add(TimeAxis(report.TrendGranularity));
        model.Axes.Add(ValueAxis(AxisPosition.Left, "Open tickets"));
        var line = Line("Backlog", Series1, "{4:#,0} open");
        foreach (var p in report.Trend)
            line.Points.Add(DateTimeAxis.CreateDataPoint(p.End.AddSeconds(-1), p.BacklogAtEnd));
        model.Series.Add(line);
        return model;
    }

    /// <summary>Resolution SLA % per period with the target as a dashed reference line.</summary>
    public static PlotModel SlaTrend(KpiReport report)
    {
        var model = NewModel();
        model.Axes.Add(TimeAxis(report.TrendGranularity));
        model.Axes.Add(ValueAxis(AxisPosition.Left, "% met", 100));
        var line = Line("Resolution SLA met", Series1, "{4:0.0}% met");
        foreach (var p in report.Trend.Where(p => p.ResolutionSlaPercent.HasValue))
            line.Points.Add(DateTimeAxis.CreateDataPoint(p.Start, p.ResolutionSlaPercent!.Value));
        model.Series.Add(line);
        model.Annotations.Add(new OxyPlot.Annotations.LineAnnotation
        {
            Type = OxyPlot.Annotations.LineAnnotationType.Horizontal,
            Y = report.Settings.SlaTargetPercent,
            Color = TargetLine,
            LineStyle = LineStyle.Dash,
            StrokeThickness = 1,
            Text = $"Target {report.Settings.SlaTargetPercent:0.#}%",
            TextColor = Ink,
            TextHorizontalAlignment = HorizontalAlignment.Left,
        });
        return model;
    }

    /// <summary>
    /// Horizontal bars, one series. Categories read top to bottom in the order given.
    /// </summary>
    public static PlotModel Bars(IReadOnlyList<string> labels, IReadOnlyList<double> values, string valueTitle,
        string trackerUnit, double? max = null, double? target = null)
    {
        var model = NewModel();
        var categories = new CategoryAxis
        {
            Position = AxisPosition.Left,
            StartPosition = 1,
            EndPosition = 0,
            GapWidth = 0.45,
            AxislineStyle = LineStyle.Solid,
            AxislineColor = OxyColor.Parse("#BBBBBB"),
            TicklineColor = OxyColors.Transparent,
            TextColor = Ink,
            IsZoomEnabled = false,
            IsPanEnabled = false,
        };
        categories.Labels.AddRange(labels);
        model.Axes.Add(categories);
        model.Axes.Add(ValueAxis(AxisPosition.Bottom, valueTitle, max));
        var series = new BarSeries
        {
            FillColor = Series1,
            StrokeThickness = 0,
            LabelPlacement = LabelPlacement.Outside,
            LabelFormatString = trackerUnit == "%" ? "{0:0.0}%" : "{0:#,0}",
            TextColor = Ink,
            TrackerFormatString = "{1}: {2:#,0.#}" + (trackerUnit == "%" ? "%" : " " + trackerUnit),
        };
        foreach (var v in values) series.Items.Add(new BarItem(v));
        model.Series.Add(series);
        if (target.HasValue)
        {
            model.Annotations.Add(new OxyPlot.Annotations.LineAnnotation
            {
                Type = OxyPlot.Annotations.LineAnnotationType.Vertical,
                X = target.Value,
                Color = TargetLine,
                LineStyle = LineStyle.Dash,
                StrokeThickness = 1,
                Text = $"Target {target.Value:0.#}%",
                TextColor = Ink,
                TextOrientation = OxyPlot.Annotations.AnnotationTextOrientation.Horizontal,
                TextVerticalAlignment = VerticalAlignment.Top,
            });
        }
        return model;
    }

    public static PlotModel SlaByPriority(KpiReport report)
    {
        var rows = report.SlaByPriority.Where(r => r.Priority != Priority.Unknown && r.ResolutionSlaPercent.HasValue).ToList();
        return Bars(rows.Select(r => r.Priority.Label()).ToList(), rows.Select(r => r.ResolutionSlaPercent!.Value).ToList(),
            "% resolved within target", "%", 100, report.Settings.SlaTargetPercent);
    }

    public static PlotModel Aging(KpiReport report) =>
        Bars(report.Aging.Select(a => a.Label).ToList(), report.Aging.Select(a => (double)a.Count).ToList(),
            "Open tickets at period end", "open");

    public static PlotModel TopBreakdown(KpiReport report, string dimension, int topN)
    {
        var breakdown = report.BreakdownFor(dimension);
        if (breakdown is null || breakdown.Rows.Count == 0) return NewModel();
        var (labels, values) = Core.Charts.ReportCharts.TopWithOther(breakdown.Rows, topN);
        return Bars(labels, values, "Tickets opened", "opened");
    }
}
