using DataProfiler.Core.Profiling;
using DataProfiler.Core.Values;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Series;

namespace DataProfiler.App.Charts;

/// <summary>
/// On-screen charts in the Microsoft palette. Backgrounds stay transparent so the glass card shows
/// through, and text and gridline colours follow the light or dark theme.
/// </summary>
public static class ChartFactory
{
    public static readonly OxyColor[] Palette =
    [
        OxyColor.Parse("#0078D4"), OxyColor.Parse("#00B7C3"), OxyColor.Parse("#8764B8"), OxyColor.Parse("#FFB900"),
        OxyColor.Parse("#E3008C"), OxyColor.Parse("#107C10"), OxyColor.Parse("#D83B01"), OxyColor.Parse("#4F6BED"),
        OxyColor.Parse("#038387"), OxyColor.Parse("#C239B3"),
    ];

    private static OxyColor Blue(bool dark) => dark ? OxyColor.Parse("#4CC2FF") : OxyColor.Parse("#0078D4");
    private static OxyColor Ink(bool dark) => dark ? OxyColor.Parse("#F3F5F9") : OxyColor.Parse("#1B1B1F");
    private static OxyColor Ink2(bool dark) => dark ? OxyColor.Parse("#B4BAC6") : OxyColor.Parse("#5C5F66");
    private static OxyColor GridColor(bool dark) => dark ? OxyColor.FromAColor(40, OxyColors.White) : OxyColor.FromAColor(28, OxyColors.Black);

    private static PlotModel NewModel(bool dark) => new()
    {
        PlotAreaBorderThickness = new OxyThickness(0),
        TextColor = Ink2(dark),
        TitleColor = Ink(dark),
        DefaultFont = "Segoe UI",
        DefaultFontSize = 11,
        Padding = new OxyThickness(4, 10, 14, 4),
        Background = OxyColors.Transparent,
        PlotAreaBackground = OxyColors.Transparent,
    };

    private static LinearAxis ValueAxis(bool dark, AxisPosition position, Func<double, string> format, double? min = 0) => new()
    {
        Position = position,
        Minimum = min ?? double.NaN,
        MaximumPadding = 0.08,
        MinimumPadding = min.HasValue ? 0 : 0.05,
        MajorGridlineStyle = LineStyle.Solid,
        MajorGridlineColor = GridColor(dark),
        AxislineStyle = LineStyle.None,
        TicklineColor = OxyColors.Transparent,
        LabelFormatter = format,
        IsZoomEnabled = false,
        IsPanEnabled = false,
    };

    private static Func<double, string> Formatter(ColumnProfile? c) =>
        c is null ? v => NumberFormat.Short(v)
        : c.Role == ColumnRole.Percentage ? v => NumberFormat.Short(v, percent: true)
        : v => NumberFormat.Short(v, c.Currency);

    /// <summary>Distribution of a number column as a histogram.</summary>
    public static PlotModel Histogram(ColumnProfile c, bool dark)
    {
        var model = NewModel(dark);
        var fmt = Formatter(c);
        model.Axes.Add(ValueAxis(dark, AxisPosition.Bottom, fmt, null));
        model.Axes.Add(ValueAxis(dark, AxisPosition.Left, v => NumberFormat.Short(v)));
        var series = new RectangleBarSeries
        {
            FillColor = OxyColor.FromAColor(210, Blue(dark)),
            StrokeColor = OxyColor.FromAColor(255, Blue(dark)),
            StrokeThickness = 0.5,
            TrackerFormatString = "{6}",
        };
        foreach (var b in c.Numeric?.Histogram ?? [])
            series.Items.Add(new RectangleBarItem(b.Lower, 0, b.Upper, b.Count) { Title = $"{fmt(b.Lower)} – {fmt(b.Upper)}: {b.Count:N0} rows" });
        model.Series.Add(series);
        if (c.Numeric is { } n)
            model.Annotations.Add(new LineAnnotation
            {
                Type = LineAnnotationType.Vertical, X = n.Median, Color = OxyColor.Parse("#FFB900"),
                StrokeThickness = 2, LineStyle = LineStyle.Dash, Text = "median", TextColor = Ink2(dark),
            });
        return model;
    }

    /// <summary>The most common values of a category as horizontal bars.</summary>
    public static PlotModel TopValues(IReadOnlyList<(string Label, double Value)> items, bool dark, Func<double, string>? format = null)
    {
        var model = NewModel(dark);
        var cats = new CategoryAxis
        {
            Position = AxisPosition.Left,
            StartPosition = 1,
            EndPosition = 0,
            AxislineStyle = LineStyle.None,
            TicklineColor = OxyColors.Transparent,
            TextColor = Ink(dark),
            GapWidth = 0.35,
            IsZoomEnabled = false,
            IsPanEnabled = false,
        };
        foreach (var i in items) cats.Labels.Add(i.Label.Length > 28 ? i.Label[..27] + "…" : i.Label);
        model.Axes.Add(cats);
        model.Axes.Add(ValueAxis(dark, AxisPosition.Bottom, format ?? (v => NumberFormat.Short(v))));
        var series = new BarSeries { FillColor = Blue(dark), StrokeThickness = 0, TrackerFormatString = "{1}: {2:#,0.##}" };
        foreach (var i in items) series.Items.Add(new BarItem(i.Value));
        model.Series.Add(series);
        return model;
    }

    /// <summary>Rows per month for a date column.</summary>
    public static PlotModel Months(IReadOnlyList<MonthCount> months, bool dark)
    {
        var model = NewModel(dark);
        model.Axes.Add(new DateTimeAxis
        {
            Position = AxisPosition.Bottom, StringFormat = "MMM yy", MajorGridlineStyle = LineStyle.None,
            AxislineStyle = LineStyle.Solid, AxislineColor = GridColor(dark), IsZoomEnabled = false, IsPanEnabled = false,
        });
        model.Axes.Add(ValueAxis(dark, AxisPosition.Left, v => NumberFormat.Short(v)));
        var series = new RectangleBarSeries { FillColor = OxyColor.FromAColor(210, Palette[1]), StrokeThickness = 0, TrackerFormatString = "{6}" };
        foreach (var m in months)
        {
            var x0 = DateTimeAxis.ToDouble(m.Month.AddDays(2));
            var x1 = DateTimeAxis.ToDouble(m.Month.AddMonths(1).AddDays(-2));
            series.Items.Add(new RectangleBarItem(x0, 0, x1, m.Count) { Title = $"{m.Month:MMM yyyy}: {m.Count:N0} rows" });
        }
        model.Series.Add(series);
        return model;
    }

    /// <summary>A monthly trend with a soft area fill, a dashed partial last month and the big moves marked.</summary>
    public static PlotModel Trend(TrendSeries t, bool dark)
    {
        var model = NewModel(dark);
        Func<double, string> fmt = t.IsPercent ? v => NumberFormat.Short(v, percent: true) : v => NumberFormat.Short(v, t.Currency);
        model.Axes.Add(new DateTimeAxis
        {
            Position = AxisPosition.Bottom, StringFormat = "MMM yy", MajorGridlineStyle = LineStyle.None,
            AxislineStyle = LineStyle.Solid, AxislineColor = GridColor(dark), IsZoomEnabled = false, IsPanEnabled = false,
        });
        model.Axes.Add(ValueAxis(dark, AxisPosition.Left, fmt));

        var full = t.LastMonthPartial ? t.Points.Take(t.Points.Count - 1).ToList() : t.Points.ToList();
        // The area gives the soft fill only; the line on top carries the stroke, markers and tracker.
        var area = new AreaSeries
        {
            Color = OxyColors.Transparent,
            Color2 = OxyColors.Transparent,
            Fill = OxyColor.FromAColor(dark ? (byte)60 : (byte)40, Blue(dark)),
            StrokeThickness = 0,
            MarkerType = MarkerType.None,
            ConstantY2 = 0,
            Selectable = false,
            TrackerFormatString = "",
        };
        var line = new LineSeries
        {
            Color = Blue(dark),
            StrokeThickness = 2.5,
            MarkerType = MarkerType.Circle,
            MarkerSize = 3,
            MarkerFill = Blue(dark),
            CanTrackerInterpolatePoints = false,
            TrackerFormatString = "{2:MMM yyyy}\n{4:#,0.##}",
        };
        foreach (var p in full)
        {
            area.Points.Add(DateTimeAxis.CreateDataPoint(p.Month, p.Value));
            line.Points.Add(DateTimeAxis.CreateDataPoint(p.Month, p.Value));
        }
        model.Series.Add(area);
        model.Series.Add(line);

        if (t.LastMonthPartial && t.Points.Count >= 2)
        {
            var partial = new LineSeries
            {
                Color = Ink2(dark), StrokeThickness = 2, LineStyle = LineStyle.Dash,
                MarkerType = MarkerType.Circle, MarkerSize = 3, MarkerFill = Ink2(dark),
                TrackerFormatString = "{2:MMM yyyy} (part month)\n{4:#,0.##}",
            };
            partial.Points.Add(DateTimeAxis.CreateDataPoint(t.Points[^2].Month, t.Points[^2].Value));
            partial.Points.Add(DateTimeAxis.CreateDataPoint(t.Points[^1].Month, t.Points[^1].Value));
            model.Series.Add(partial);
        }

        void Mark(TrendMove? move, OxyColor color, string label, bool below)
        {
            if (move is null) return;
            model.Annotations.Add(new PointAnnotation
            {
                X = DateTimeAxis.ToDouble(move.Month), Y = move.After, Size = 7, Fill = color,
                Stroke = OxyColors.White, StrokeThickness = 2,
                Text = $"{label} {NumberFormat.Pct(Math.Abs(move.ChangeShare), 0)}", TextColor = color,
                TextVerticalAlignment = below ? VerticalAlignment.Top : VerticalAlignment.Bottom, FontWeight = FontWeights.Bold,
                TextMargin = 10,
            });
        }
        Mark(t.BiggestDrop, OxyColor.Parse(dark ? "#FF99A4" : "#C42B1C"), "▼", below: true);
        Mark(t.BiggestRise is { ChangeShare: >= 0.2 } r ? r : null, OxyColor.Parse(dark ? "#6CCB5F" : "#107C10"), "▲", below: false);
        return model;
    }
}
