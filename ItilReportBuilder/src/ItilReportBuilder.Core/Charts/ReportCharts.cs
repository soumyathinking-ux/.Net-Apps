using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Models;

namespace ItilReportBuilder.Core.Charts;

public sealed record NamedChart(string Key, string Title, string Caption, string Svg);

/// <summary>The standard chart set for a report, as SVG, used by the HTML and PDF exports.</summary>
public static class ReportCharts
{
    public static IReadOnlyList<NamedChart> Build(KpiReport report, int width = 680)
    {
        var charts = new List<NamedChart>();
        var labels = report.Trend.Select(p => p.Label).ToList();

        charts.Add(new("volume", $"{report.TrendGranularity} incidents opened and resolved",
            "When the orange line sits below the blue one, work is coming in faster than it is being closed.",
            SvgCharts.Line(labels,
            [
                new ChartSeries("Opened", report.Trend.Select(p => (double?)p.Opened).ToList(), SvgCharts.Series1),
                new ChartSeries("Resolved", report.Trend.Select(p => (double?)p.Resolved).ToList(), SvgCharts.Series2),
            ], "Incidents", width)));

        charts.Add(new("backlog", "Open backlog at the end of each period",
            "Incidents still open at each point in time.",
            SvgCharts.Line(labels, [new ChartSeries("Open backlog", report.Trend.Select(p => (double?)p.BacklogAtEnd).ToList(), SvgCharts.Series1)], "Open incidents", width)));

        var withSla = report.Trend.Where(p => p.ResolutionSlaPercent is not null).ToList();
        if (withSla.Count > 0)
        {
            charts.Add(new("sla-trend", $"{report.TrendGranularity} resolution SLA met",
                $"Dashed line: the {Format.Percent(report.Settings.SlaTargetPercent)} target.",
                SvgCharts.Columns(report.Trend.Select(p => p.Label).ToList(), report.Trend.Select(p => p.ResolutionSlaPercent).ToList(),
                    "SLA met (%)", target: report.Settings.SlaTargetPercent, targetLabel: $"Target {Format.Percent(report.Settings.SlaTargetPercent)}",
                    fixedMax: 100, valueSuffix: "%", width: width)));
        }

        var bySla = report.SlaByPriority.Where(p => p.Priority != Priority.Unknown).ToList();
        if (bySla.Any(p => p.ResolutionSlaPercent is not null))
        {
            charts.Add(new("sla-priority", "Resolution SLA met by priority",
                "Each bar is the share of incidents of that priority resolved within target.",
                SvgCharts.Columns(bySla.Select(p => p.Priority.Short()).ToList(), bySla.Select(p => p.ResolutionSlaPercent).ToList(),
                    "SLA met (%)", target: report.Settings.SlaTargetPercent, targetLabel: $"Target {Format.Percent(report.Settings.SlaTargetPercent)}",
                    fixedMax: 100, valueSuffix: "%", width: width)));
        }

        charts.Add(new("aging", "Age of open incidents at period end",
            "How long the current backlog has been waiting, from when each incident was opened.",
            SvgCharts.Columns(report.Aging.Select(a => a.Label).ToList(), report.Aging.Select(a => (double?)a.Count).ToList(), "Open incidents", width: width)));

        AddTop(charts, report, KpiCalculator.DimCategory, "category", "Top categories by incidents opened", width);
        AddTop(charts, report, KpiCalculator.DimGroup, "group", "Assignment groups by incidents opened", width);
        return charts;
    }

    private static void AddTop(List<NamedChart> charts, KpiReport report, string dimension, string key, string title, int width)
    {
        var b = report.BreakdownFor(dimension);
        if (b is null || b.Rows.Count == 0) return;
        var (labels, values) = TopWithOther(b.Rows, report.Settings.TopN);
        charts.Add(new(key, title, b.Rows.Count > report.Settings.TopN ? $"Top {report.Settings.TopN}; the rest are grouped as Other." : "",
            SvgCharts.HorizontalBars(labels, values, width: width)));
    }

    public static (List<string> labels, List<double> values) TopWithOther(IReadOnlyList<BreakdownRow> rows, int topN)
    {
        var sorted = rows.OrderByDescending(r => r.Opened).ToList();
        var labels = sorted.Take(topN).Select(r => r.Name).ToList();
        var values = sorted.Take(topN).Select(r => (double)r.Opened).ToList();
        if (sorted.Count > topN)
        {
            labels.Add("Other");
            values.Add(sorted.Skip(topN).Sum(r => r.Opened));
        }
        return (labels, values);
    }
}
