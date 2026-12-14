using System.Net;
using System.Text;
using DataProfiler.Core.Insights;
using DataProfiler.Core.Profiling;
using DataProfiler.Core.Values;

namespace DataProfiler.Core.Export;

/// <summary>
/// A single self-contained HTML report with a frosted-glass Fluent look. Opens in any
/// browser and prints cleanly to PDF.
/// </summary>
public static class HtmlReportExporter
{
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    public static void Write(DatasetProfile p, string path) => File.WriteAllText(path, Render(p), new UTF8Encoding(false));

    public static string Render(DatasetProfile p)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.Append($"<title>Data profile · {E(p.Source)}</title><style>{Css}</style></head><body>");
        sb.Append("<div class=\"aurora\"><span class=\"b1\"></span><span class=\"b2\"></span><span class=\"b3\"></span></div><main>");

        // Header
        sb.Append($"<header class=\"glass hero\"><div><div class=\"eyebrow\">Data profile</div><h1>{E(p.Source)}</h1>");
        sb.Append($"<p class=\"muted\">{E(p.Format)} · {p.TotalRows:N0} rows · {p.ColumnCount} columns · profiled {p.ProfiledAt:dd MMM yyyy, HH:mm}{(p.IsSampled ? $" · sample of {p.Rows:N0} rows" : "")}</p></div>");
        sb.Append($"<div class=\"score\">{SvgCharts.Gauge(p.Quality.Overall)}<div class=\"grade\">{E(p.Quality.Grade)}</div></div></header>");

        // Summary + KPIs
        sb.Append($"<section class=\"glass\"><h2>Executive summary</h2><p class=\"lead\">{E(p.ExecutiveSummary)}</p>");
        sb.Append("<div class=\"kpis\">");
        Kpi(sb, "Rows", NumberFormat.Count(p.TotalRows));
        Kpi(sb, "Columns", p.ColumnCount.ToString());
        Kpi(sb, "Cells filled", NumberFormat.Pct(p.CompletenessShare));
        Kpi(sb, "Duplicate rows", NumberFormat.Count(p.DuplicateRows));
        Kpi(sb, "Critical issues", p.InsightCount(Severity.Critical).ToString(), p.InsightCount(Severity.Critical) > 0 ? "bad" : "good");
        Kpi(sb, "Business signals", p.InsightCount(Severity.Opportunity).ToString());
        sb.Append("</div>");
        sb.Append("<div class=\"bars4\">");
        Meter(sb, "Completeness", p.Quality.Completeness);
        Meter(sb, "Validity", p.Quality.Validity);
        Meter(sb, "Uniqueness", p.Quality.Uniqueness);
        Meter(sb, "Consistency", p.Quality.Consistency);
        sb.Append("</div></section>");

        // Findings
        sb.Append("<section class=\"glass\"><h2>Findings and recommendations</h2><div class=\"findings\">");
        foreach (var i in p.Insights)
        {
            var cls = i.Severity.ToString().ToLowerInvariant();
            sb.Append($"<article class=\"finding {cls}\"><div class=\"tag\">{E(i.SeverityLabel)} · {E(i.AreaLabel)}</div><h3>{E(i.Title)}</h3><p>{E(i.Detail)}</p><p class=\"rec\"><b>Recommendation:</b> {E(i.Recommendation)}</p></article>");
        }
        sb.Append("</div></section>");

        // Trend
        var trend = p.Trends.FirstOrDefault(t => t.Measure is not null) ?? p.Trends.FirstOrDefault();
        if (trend is not null)
        {
            Func<double, string> fmt = trend.IsPercent ? v => NumberFormat.Short(v, percent: true) : trend.Measure is null ? v => NumberFormat.Count((long)v) : v => NumberFormat.Short(v, trend.Currency);
            sb.Append($"<section class=\"glass\"><h2>{E(trend.Label)} by month</h2><p class=\"muted\">By {E(trend.DateColumn)}.{(trend.LastMonthPartial ? " The dashed segment is a part-month." : "")}</p>");
            sb.Append(SvgCharts.Line(trend.Points.Select(x => (x.Month, x.Value)).ToList(), fmt, trend.LastMonthPartial, highlight: trend.BiggestDrop?.Month));
            if (trend.BiggestDrop is { Drivers.Count: > 0 } drop)
            {
                sb.Append($"<h3>What drove the {drop.Month:MMMM yyyy} dip</h3>");
                sb.Append(SvgCharts.Bars(drop.Drivers.Select(d => ($"{d.Category}: {d.Group}", d.Change)).ToList(), fmt, color: "#D83B01"));
            }
            sb.Append("</section>");
        }

        // Correlations
        var measures = p.NumericMeasures;
        if (measures.Count >= 2)
        {
            var names = measures.Take(12).ToList();
            double R(int i, int j)
            {
                var c = p.Correlations.FirstOrDefault(x => (x.ColumnA == names[i] && x.ColumnB == names[j]) || (x.ColumnA == names[j] && x.ColumnB == names[i]));
                return c?.R ?? double.NaN;
            }
            sb.Append("<section class=\"glass\"><h2>How the numbers move together</h2><p class=\"muted\">Blue means they rise together, orange means one falls as the other rises. Darker is stronger.</p>");
            sb.Append(SvgCharts.Heatmap(names, R));
            sb.Append("</section>");
        }

        // Columns
        sb.Append("<section class=\"glass\"><h2>Column by column</h2><div class=\"cols\">");
        foreach (var c in p.Columns)
        {
            sb.Append($"<article class=\"col\"><div class=\"colhead\"><h3>{E(c.Name)}</h3><span class=\"pill\">{E(c.TypeLabel)}</span></div>");
            sb.Append("<div class=\"facts\">");
            Fact(sb, "Filled", NumberFormat.Pct(1 - c.MissingShare));
            Fact(sb, "Distinct", NumberFormat.Count(c.Distinct));
            if (c.Invalid > 0) Fact(sb, "Invalid", NumberFormat.Count(c.Invalid));
            if (c.Numeric is { } n)
            {
                string V(double v) => c.Role == ColumnRole.Percentage ? NumberFormat.Full(v, percent: true) : NumberFormat.Full(v, c.Currency);
                Fact(sb, "Min", V(n.Min)); Fact(sb, "Median", V(n.Median)); Fact(sb, "Mean", V(n.Mean)); Fact(sb, "Max", V(n.Max));
                if (n.Outliers > 0) Fact(sb, "Outliers", NumberFormat.Count(n.Outliers));
            }
            if (c.Dates is { } d) { Fact(sb, "From", d.Min.ToString("dd MMM yyyy")); Fact(sb, "To", d.Max.ToString("dd MMM yyyy")); }
            if (c.Text is { } t) Fact(sb, "Avg length", t.AvgLength.ToString("0"));
            sb.Append("</div>");
            if (c.Numeric is { Histogram.Count: > 1 } num && c.IsMeasure)
            {
                Func<double, string> f = c.Role == ColumnRole.Percentage ? v => NumberFormat.Short(v, percent: true) : v => NumberFormat.Short(v, c.Currency);
                sb.Append(SvgCharts.Histogram(num.Histogram.Select(b => (b.Lower, b.Upper, b.Count)).ToList(), f));
            }
            else if (c.TopValues.Count > 0 && c.Role is not ColumnRole.Identifier and not ColumnRole.FreeText and not ColumnRole.Email and not ColumnRole.Url)
            {
                sb.Append(SvgCharts.Bars(c.TopValues.Take(6).Select(v => (v.Value, (double)v.Count)).ToList(), v => v.ToString("N0"), barHeight: 18));
            }
            sb.Append("</article>");
        }
        sb.Append("</div></section>");

        // Notes
        sb.Append("<section class=\"glass\"><h2>How the file was read</h2><ul>");
        foreach (var n in p.LoadNotes) sb.Append($"<li>{E(n)}</li>");
        sb.Append($"<li>Profiled in {p.Elapsed.TotalSeconds:0.0} seconds.</li></ul></section>");

        sb.Append("<footer>Made with Data Profiler · © 2026 Soumyadeep Sarkar · All rights reserved</footer></main></body></html>");
        return sb.ToString();
    }

    private static void Kpi(StringBuilder sb, string label, string value, string cls = "") =>
        sb.Append($"<div class=\"kpi {cls}\"><div class=\"kv\">{E(value)}</div><div class=\"kl\">{E(label)}</div></div>");

    private static void Meter(StringBuilder sb, string label, double share) =>
        sb.Append($"<div class=\"meter\"><div class=\"ml\"><span>{E(label)}</span><b>{NumberFormat.Pct(share)}</b></div><div class=\"track\"><div class=\"fill\" style=\"width:{Math.Clamp(share * 100, 0, 100):0.#}%\"></div></div></div>");

    private static void Fact(StringBuilder sb, string label, string value) =>
        sb.Append($"<div><span>{E(label)}</span><b>{E(value)}</b></div>");

    private const string Css = """
        :root{--accent:#0078D4;--text:#201F1E;--muted:#605E5C;--glass:rgba(255,255,255,.62);--edge:rgba(255,255,255,.75);--shadow:0 8px 32px rgba(0,40,90,.12);color-scheme:light dark}
        @media (prefers-color-scheme:dark){:root{--text:#F3F2F1;--muted:#C8C6C4;--glass:rgba(32,32,36,.55);--edge:rgba(255,255,255,.14);--shadow:0 8px 32px rgba(0,0,0,.45)}body{background:#0B1220}}
        *{box-sizing:border-box}body{margin:0;font-family:"Segoe UI Variable Text","Segoe UI",system-ui,sans-serif;color:var(--text);background:#EEF3FA;line-height:1.45}
        .aurora{position:fixed;inset:0;z-index:-1;overflow:hidden}.aurora span{position:absolute;border-radius:50%;filter:blur(90px);opacity:.55}
        .b1{width:560px;height:560px;background:#0078D4;top:-160px;left:-120px}.b2{width:520px;height:520px;background:#00B7C3;bottom:-180px;right:-120px}.b3{width:440px;height:440px;background:#8764B8;top:30%;left:45%;opacity:.35!important}
        main{max-width:1180px;margin:0 auto;padding:28px 20px 40px}
        .glass{background:var(--glass);backdrop-filter:blur(24px) saturate(160%);-webkit-backdrop-filter:blur(24px) saturate(160%);border:1px solid var(--edge);border-radius:16px;box-shadow:var(--shadow);padding:22px 26px;margin-bottom:18px}
        .hero{display:flex;justify-content:space-between;align-items:center;gap:20px}.eyebrow{color:var(--accent);font-weight:600;letter-spacing:.06em;text-transform:uppercase;font-size:12px}
        h1{font-size:28px;margin:4px 0 6px;font-weight:600}h2{font-size:20px;margin:0 0 12px;font-weight:600}h3{font-size:15px;margin:0 0 6px;font-weight:600}
        .muted{color:var(--muted);margin:0}.lead{font-size:16px}.score{text-align:center}.grade{font-weight:600;color:var(--accent)}
        .gnum{font-size:40px;font-weight:600;fill:var(--text)}.lbl{font-size:11px;fill:var(--muted)}.val{font-size:11px;fill:var(--text);font-weight:600}
        .axis,.grid{stroke:rgba(127,127,127,.25);stroke-width:1}.cell{font-size:11px;fill:var(--text)}.cell.on{fill:#fff}
        .kpis{display:grid;grid-template-columns:repeat(6,1fr);gap:12px;margin:16px 0}.kpi{background:rgba(127,127,127,.08);border-radius:12px;padding:12px 14px}
        .kv{font-size:24px;font-weight:600}.kl{color:var(--muted);font-size:12px}.kpi.bad .kv{color:#D13438}.kpi.good .kv{color:#107C10}
        .bars4{display:grid;grid-template-columns:repeat(4,1fr);gap:16px}.ml{display:flex;justify-content:space-between;font-size:13px}.track{height:8px;border-radius:4px;background:rgba(127,127,127,.18);margin-top:6px}.fill{height:8px;border-radius:4px;background:linear-gradient(90deg,#0078D4,#00B7C3)}
        .findings{display:grid;grid-template-columns:1fr 1fr;gap:12px}.finding{border-radius:12px;padding:14px 16px;background:rgba(127,127,127,.07);border-left:4px solid #8A8886}
        .finding p{margin:4px 0;font-size:14px}.finding .rec{color:var(--muted)}.tag{font-size:11px;font-weight:600;text-transform:uppercase;letter-spacing:.04em;color:var(--muted);margin-bottom:4px}
        .finding.critical{border-color:#D13438}.finding.warning{border-color:#FFB900}.finding.opportunity{border-color:#0078D4}.finding.good{border-color:#107C10}.finding.info{border-color:#8764B8}
        .chart{width:100%;height:auto;display:block;margin-top:8px}.gauge{display:block}
        .cols{display:grid;grid-template-columns:1fr 1fr;gap:14px}.col{border-radius:12px;padding:14px 16px;background:rgba(127,127,127,.07)}
        .colhead{display:flex;justify-content:space-between;align-items:center;gap:8px}.pill{font-size:11px;padding:2px 10px;border-radius:999px;background:rgba(0,120,212,.14);color:var(--accent);font-weight:600;white-space:nowrap}
        .facts{display:flex;flex-wrap:wrap;gap:6px 18px;font-size:13px;margin:6px 0}.facts span{color:var(--muted);margin-right:6px}
        ul{margin:0;padding-left:20px}footer{text-align:center;color:var(--muted);font-size:12px;margin-top:24px}
        @media (max-width:900px){.kpis{grid-template-columns:repeat(3,1fr)}.findings,.cols{grid-template-columns:1fr}.bars4{grid-template-columns:1fr 1fr}}
        @media print{.aurora{display:none}body{background:#fff}.glass{box-shadow:none;backdrop-filter:none;background:#fff;border:1px solid #E1DFDD;break-inside:avoid}.finding,.col{break-inside:avoid}}
        """;
}
