using System.Net;
using System.Text;
using ItilReportBuilder.Core.Charts;
using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Models;
using ItilReportBuilder.Core.Parsing;

namespace ItilReportBuilder.Core.Export;

/// <summary>A single self-contained HTML file: inline CSS and SVG, no scripts, prints cleanly to A4.</summary>
public static class HtmlReportExporter
{
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    public static void Export(KpiReport report, string path) => File.WriteAllText(path, Render(report), new UTF8Encoding(false));

    public static string Render(KpiReport report)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append($"<title>{E(report.Title)}</title><style>{Css}</style></head><body><main class=\"report\">");

        // Header
        sb.Append("<header class=\"masthead\">");
        if (report.Organisation.Length > 0) sb.Append($"<div class=\"org\">{E(report.Organisation)}</div>");
        sb.Append($"<h1>{E(report.Title)}</h1>");
        sb.Append($"<div class=\"meta\"><span>Period: <strong>{E(report.PeriodLabel)}</strong></span>");
        sb.Append($"<span>Source: {E(report.SourceName)}</span>");
        sb.Append($"<span>Generated {E(report.GeneratedAt.ToString("d MMM yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture))}</span></div>");
        sb.Append("</header>");

        // Executive summary
        sb.Append("<section><h2>Executive summary</h2><ul class=\"highlights\">");
        foreach (var h in report.Highlights) sb.Append($"<li>{E(h)}</li>");
        sb.Append("</ul></section>");

        // KPI tiles
        sb.Append("<section><h2>Key measures</h2><div class=\"tiles\">");
        foreach (var t in report.Tiles)
        {
            sb.Append($"<div class=\"tile\" title=\"{E(t.Definition)}\"><div class=\"tile-name\">{E(t.Name)}</div>");
            sb.Append($"<div class=\"tile-value\">{E(t.Value)}</div><div class=\"tile-detail\">{E(t.Detail)}</div>");
            if (t.Rag != Rag.None)
                sb.Append($"<div class=\"rag\"><span class=\"dot\" style=\"background:{ReportText.RagColor(t.Rag)}\">{ReportText.RagIcon(t.Rag)}</span>{E(ReportText.RagLabel(t.Rag))}</div>");
            sb.Append("</div>");
        }
        sb.Append("</div></section>");

        // Charts
        sb.Append("<section><h2>Trends and distribution</h2><div class=\"charts\">");
        foreach (var c in ReportCharts.Build(report))
        {
            sb.Append($"<figure class=\"chart\"><figcaption><strong>{E(c.Title)}</strong>");
            if (c.Caption.Length > 0) sb.Append($"<span>{E(c.Caption)}</span>");
            sb.Append($"</figcaption><div class=\"svg\">{c.Svg}</div></figure>");
        }
        sb.Append("</div>");
        sb.Append("<details><summary>Trend as a table</summary><table><thead><tr><th>Period</th><th class=\"n\">Opened</th><th class=\"n\">Resolved</th><th class=\"n\">Backlog at end</th><th class=\"n\">Resolution SLA</th><th class=\"n\">Median resolve</th></tr></thead><tbody>");
        foreach (var p in report.Trend)
            sb.Append($"<tr><td>{E(p.Label)}</td><td class=\"n\">{p.Opened}</td><td class=\"n\">{p.Resolved}</td><td class=\"n\">{p.BacklogAtEnd}</td><td class=\"n\">{E(Format.Percent(p.ResolutionSlaPercent))}</td><td class=\"n\">{E(Format.Hours(p.MttrMedianHours))}</td></tr>");
        sb.Append("</tbody></table></details></section>");

        // SLA by priority
        sb.Append("<section class=\"break\"><h2>SLA performance by priority</h2><table><thead><tr><th>Priority</th><th>Response target</th><th>Resolution target</th><th class=\"n\">Opened</th><th class=\"n\">Resolved</th><th class=\"n\">Response SLA</th><th class=\"n\">Resolution SLA</th><th class=\"n\">Median resolve</th><th class=\"n\">Open past target</th></tr></thead><tbody>");
        foreach (var p in report.SlaByPriority)
        {
            sb.Append($"<tr><td>{E(p.Priority.Label())}</td><td>{E(p.ResponseTarget)}</td><td>{E(p.ResolutionTarget)}</td><td class=\"n\">{p.Opened}</td><td class=\"n\">{p.Resolved}</td>");
            sb.Append($"<td class=\"n\">{SlaCell(p.ResponseSlaPercent, report.Settings.SlaTargetPercent)}</td><td class=\"n\">{SlaCell(p.ResolutionSlaPercent, report.Settings.SlaTargetPercent)}</td>");
            sb.Append($"<td class=\"n\">{E(Format.Hours(p.MttrMedianHours))}</td><td class=\"n\">{p.OpenPastTarget}</td></tr>");
        }
        sb.Append("</tbody></table></section>");

        // Breakdowns
        foreach (var b in report.Breakdowns.Where(b => b.Dimension != KpiCalculator.DimPriority))
        {
            sb.Append($"<section><h2>By {E(b.Dimension.ToLowerInvariant())}</h2><table><thead><tr><th>{E(b.Dimension)}</th><th class=\"n\">Opened</th><th class=\"n\">Share</th><th class=\"n\">Resolved</th><th class=\"n\">Open at end</th><th class=\"n\">Median resolve</th><th class=\"n\">Resolution SLA</th></tr></thead><tbody>");
            foreach (var r in b.Rows)
            {
                sb.Append($"<tr><td>{E(r.Name)}</td><td class=\"n\">{r.Opened}</td><td class=\"n\"><span class=\"share\"><span style=\"width:{Math.Min(100, r.SharePercent).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}%\"></span></span>{E(Format.Percent(r.SharePercent))}</td>");
                sb.Append($"<td class=\"n\">{r.Resolved}</td><td class=\"n\">{r.Backlog}</td><td class=\"n\">{E(Format.Hours(r.MttrMedianHours))}</td><td class=\"n\">{SlaCell(r.ResolutionSlaPercent, report.Settings.SlaTargetPercent)}</td></tr>");
            }
            sb.Append("</tbody></table></section>");
        }

        // Aging
        var priorities = report.Aging.SelectMany(a => a.ByPriority.Keys).Distinct().OrderBy(p => p == Priority.Unknown ? 99 : (int)p).ToList();
        sb.Append("<section><h2>Backlog aging at period end</h2><table><thead><tr><th>Age</th>");
        foreach (var p in priorities) sb.Append($"<th class=\"n\">{E(p.Short())}</th>");
        sb.Append("<th class=\"n\">Total</th></tr></thead><tbody>");
        foreach (var a in report.Aging)
        {
            sb.Append($"<tr><td>{E(a.Label)}</td>");
            foreach (var p in priorities) sb.Append($"<td class=\"n\">{(a.ByPriority.TryGetValue(p, out var n) ? n : 0)}</td>");
            sb.Append($"<td class=\"n\"><strong>{a.Count}</strong></td></tr>");
        }
        sb.Append("</tbody></table></section>");

        // Data quality
        var q = report.Quality;
        sb.Append("<section class=\"break\"><h2>Data quality</h2>");
        sb.Append($"<p><strong>{Format.Number(q.ImportedRows)}</strong> of {Format.Number(q.SourceRows)} rows imported; {Format.Number(q.SkippedRows)} skipped. {Format.Percent(q.Score)} of rows were clean. Dates read as: {E(q.DateOrderUsed)}.</p>");
        if (q.Issues.Count == 0) sb.Append("<p>No problems found.</p>");
        else
        {
            sb.Append("<table><thead><tr><th>Severity</th><th>Issue</th><th class=\"n\">Rows</th><th>Example rows</th></tr></thead><tbody>");
            foreach (var i in q.Issues)
                sb.Append($"<tr><td><span class=\"sev sev-{i.Severity.ToString().ToLowerInvariant()}\">{i.Severity}</span></td><td>{E(i.Message)}</td><td class=\"n\">{(i.Count == 0 ? "" : i.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))}</td><td>{E(string.Join(", ", i.ExampleRows))}</td></tr>");
            sb.Append("</tbody></table>");
        }
        sb.Append("</section>");

        // Method
        var s = report.Settings;
        sb.Append("<section><h2>Definitions and settings</h2>");
        sb.Append($"<p>{E(ReportText.SlaSourceText(s))} SLA clock: {E(ReportText.SlaClockText(s))}. SLA target for red/amber/green: {E(Format.Percent(s.SlaTargetPercent))} (amber within 5 points).</p>");
        sb.Append("<table><thead><tr><th>Priority</th><th>Response target</th><th>Resolution target</th></tr></thead><tbody>");
        foreach (var t in s.SlaTargets.OrderBy(t => t.Priority))
            sb.Append($"<tr><td>{E(t.Priority.Label())}</td><td>{E(Format.TargetHours(t.ResponseHours, t.TwentyFourSeven))}</td><td>{E(Format.TargetHours(t.ResolutionHours, t.TwentyFourSeven))}</td></tr>");
        sb.Append("</tbody></table><dl class=\"defs\">");
        foreach (var t in report.Tiles) sb.Append($"<dt>{E(t.Name)}</dt><dd>{E(t.Definition)}</dd>");
        sb.Append($"</dl><p class=\"muted\">{E(ReportText.Method)}</p></section>");

        sb.Append("<footer>Made with ITIL Report Builder</footer></main></body></html>");
        return sb.ToString();
    }

    private static string SlaCell(double? pct, double target)
    {
        if (pct is not { } p) return "n/a";
        var rag = p >= target ? Rag.Green : p >= target - 5 ? Rag.Amber : Rag.Red;
        return $"<span class=\"pill\" style=\"border-color:{ReportText.RagColor(rag)}\" title=\"{E(ReportText.RagLabel(rag))}\"><span class=\"mini\" style=\"color:{ReportText.RagColor(rag)}\">{ReportText.RagIcon(rag)}</span>{E(Format.Percent(p))}</span>";
    }

    private const string Css = """
        :root { --ink:#191919; --ink2:#666666; --line:#e6e6e6; --panel:#f7f7f8; --accent:#257de0; }
        * { box-sizing: border-box; }
        body { margin:0; background:#eef0f3; color:var(--ink); font: 14px/1.5 "Segoe UI", Arial, Helvetica, sans-serif; }
        .report { max-width: 1120px; margin: 24px auto; background:#fff; padding: 36px 44px; border-radius: 10px; box-shadow: 0 1px 3px rgba(0,0,0,.08); }
        .masthead { border-bottom: 3px solid var(--accent); padding-bottom: 14px; margin-bottom: 8px; }
        .org { text-transform: uppercase; letter-spacing: .08em; font-size: 12px; color: var(--ink2); font-weight: 600; }
        h1 { margin: 2px 0 8px; font-size: 28px; font-weight: 650; }
        h2 { font-size: 18px; margin: 28px 0 12px; font-weight: 650; }
        .meta { display:flex; flex-wrap: wrap; gap: 6px 22px; color: var(--ink2); font-size: 13px; }
        .highlights { margin: 0; padding-left: 20px; }
        .highlights li { margin: 4px 0; }
        .tiles { display:grid; grid-template-columns: repeat(4, 1fr); gap: 12px; }
        .tile { background: var(--panel); border: 1px solid var(--line); border-radius: 8px; padding: 12px 14px; }
        .tile-name { font-size: 12px; color: var(--ink2); font-weight: 600; }
        .tile-value { font-size: 26px; font-weight: 650; margin: 2px 0; }
        .tile-detail { font-size: 12px; color: var(--ink2); min-height: 18px; }
        .rag { margin-top: 6px; font-size: 12px; font-weight: 600; display:flex; align-items:center; gap:6px; }
        .dot { display:inline-flex; width: 16px; height: 16px; border-radius: 50%; color:#fff; font-size: 9px; align-items:center; justify-content:center; }
        .charts { display:grid; grid-template-columns: 1fr 1fr; gap: 18px; }
        .chart { margin:0; border:1px solid var(--line); border-radius: 8px; padding: 12px 14px 8px; break-inside: avoid; }
        .chart figcaption { display:flex; flex-direction: column; margin-bottom: 6px; }
        .chart figcaption span { font-size: 12px; color: var(--ink2); }
        .svg svg { width: 100%; height: auto; display:block; }
        table { width:100%; border-collapse: collapse; font-size: 13px; }
        th { text-align:left; font-weight:600; color: var(--ink2); border-bottom: 1px solid #cfcfcf; padding: 6px 8px; }
        td { border-bottom: 1px solid var(--line); padding: 6px 8px; vertical-align: middle; }
        .n { text-align:right; font-variant-numeric: tabular-nums; white-space: nowrap; }
        .pill { display:inline-flex; gap:5px; align-items:center; border-left: 3px solid; padding-left: 6px; }
        .mini { font-size: 10px; }
        .share { display:inline-block; width: 60px; height: 6px; background: var(--line); border-radius: 3px; margin-right: 8px; vertical-align: middle; overflow:hidden; }
        .share span { display:block; height:100%; background: var(--accent); border-radius: 3px; }
        .sev { font-size: 11px; font-weight: 600; padding: 1px 8px; border-radius: 10px; background:#eee; }
        .sev-error { background:#fde2e2; color:#8a1c1c; } .sev-warning { background:#fff1cc; color:#6b4a00; } .sev-info { background:#e3eefc; color:#174a87; }
        details { margin-top: 12px; } summary { cursor: pointer; color: var(--accent); font-weight: 600; }
        .defs dt { font-weight: 600; margin-top: 8px; } .defs dd { margin: 0 0 0 0; color: var(--ink2); }
        .muted { color: var(--ink2); font-size: 12px; }
        footer { margin-top: 36px; padding-top: 10px; border-top: 1px solid var(--line); color: var(--ink2); font-size: 12px; }
        @media (max-width: 860px) { .tiles { grid-template-columns: repeat(2, 1fr); } .charts { grid-template-columns: 1fr; } .report { padding: 20px; margin: 0; border-radius: 0; } }
        @media print { body { background:#fff; } .report { box-shadow:none; margin:0; max-width:none; padding: 0; } .break { break-before: page; } details { display:none; } @page { size: A4; margin: 14mm; } }
        """;
}
