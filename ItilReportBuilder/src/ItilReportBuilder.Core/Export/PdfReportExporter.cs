using System.Globalization;
using ItilReportBuilder.Core.Charts;
using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ItilReportBuilder.Core.Export;

/// <summary>An A4 PDF built with QuestPDF (Community licence), using the same SVG charts as the HTML report.</summary>
public static class PdfReportExporter
{
    private const string Ink = "#191919";
    private const string Ink2 = "#666666";
    private const string Line = "#e6e6e6";
    private const string Panel = "#f7f7f8";
    private const string Accent = "#257de0";

    static PdfReportExporter()
    {
        // Free for individuals and organisations under USD 1M annual revenue. See README.
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static void Export(KpiReport report, string path) => File.WriteAllBytes(path, Render(report));

    public static byte[] Render(KpiReport report)
    {
        var charts = ReportCharts.Build(report);
        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(14, Unit.Millimetre);
                page.DefaultTextStyle(x => x.FontSize(9).FontColor(Ink));

                page.Header().Element(h => Header(h, report));
                page.Content().PaddingTop(8).Column(col =>
                {
                    col.Spacing(10);

                    Section(col, "Executive summary");
                    col.Item().Column(list =>
                    {
                        list.Spacing(3);
                        foreach (var h in report.Highlights)
                            list.Item().Row(row =>
                            {
                                row.ConstantItem(10).Text("•");
                                row.RelativeItem().Text(h);
                            });
                    });

                    Section(col, "Key measures");
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c => { for (var i = 0; i < 4; i++) c.RelativeColumn(); });
                        foreach (var t in report.Tiles)
                            table.Cell().Padding(3).Element(cell => Tile(cell, t));
                    });

                    foreach (var chart in charts)
                    {
                        col.Item().ShowEntire().Column(c =>
                        {
                            c.Item().Text(chart.Title).SemiBold().FontSize(10);
                            if (chart.Caption.Length > 0) c.Item().Text(chart.Caption).FontColor(Ink2).FontSize(8);
                            c.Item().PaddingTop(4).Svg(chart.Svg).FitWidth();
                        });
                    }

                    col.Item().PageBreak();
                    Section(col, "SLA performance by priority");
                    var target = report.Settings.SlaTargetPercent;
                    SimpleTable(col,
                        ["Priority", "Resolution target", "Opened", "Resolved", "Response SLA", "Resolution SLA", "Median resolve", "Open past target"],
                        [3, 3, 1.4f, 1.4f, 1.8f, 1.8f, 1.8f, 1.6f],
                        report.SlaByPriority.Select(p => new[]
                        {
                            p.Priority.Label(), p.ResolutionTarget, Format.Number(p.Opened), Format.Number(p.Resolved),
                            Format.Percent(p.ResponseSlaPercent), Format.Percent(p.ResolutionSlaPercent), Format.Hours(p.MttrMedianHours), Format.Number(p.OpenPastTarget),
                        }),
                        firstNumeric: 2);

                    foreach (var b in report.Breakdowns.Where(b => b.Dimension != KpiCalculator.DimPriority))
                    {
                        Section(col, "By " + b.Dimension.ToLowerInvariant());
                        SimpleTable(col,
                            [b.Dimension, "Opened", "Share", "Resolved", "Open at end", "Median resolve", "Resolution SLA"],
                            [4, 1.4f, 1.4f, 1.4f, 1.6f, 1.8f, 1.8f],
                            b.Rows.Select(r => new[]
                            {
                                r.Name, Format.Number(r.Opened), Format.Percent(r.SharePercent), Format.Number(r.Resolved), Format.Number(r.Backlog),
                                Format.Hours(r.MttrMedianHours), Format.Percent(r.ResolutionSlaPercent),
                            }),
                            firstNumeric: 1);
                    }

                    Section(col, "Backlog aging at period end");
                    var priorities = report.Aging.SelectMany(a => a.ByPriority.Keys).Distinct().OrderBy(p => p == Priority.Unknown ? 99 : (int)p).ToList();
                    var agingHeaders = new List<string> { "Age" };
                    agingHeaders.AddRange(priorities.Select(p => p.Short()));
                    agingHeaders.Add("Total");
                    SimpleTable(col, agingHeaders, [3, .. priorities.Select(_ => 1f), 1.2f],
                        report.Aging.Select(a =>
                        {
                            var cells = new List<string> { a.Label };
                            cells.AddRange(priorities.Select(p => (a.ByPriority.TryGetValue(p, out var n) ? n : 0).ToString(CultureInfo.InvariantCulture)));
                            cells.Add(a.Count.ToString(CultureInfo.InvariantCulture));
                            return cells.ToArray();
                        }),
                        firstNumeric: 1);

                    var q = report.Quality;
                    Section(col, "Data quality");
                    col.Item().Text($"{Format.Number(q.ImportedRows)} of {Format.Number(q.SourceRows)} rows imported; {Format.Number(q.SkippedRows)} skipped. {Format.Percent(q.Score)} of rows were clean. Dates read as: {q.DateOrderUsed}.");
                    if (q.Issues.Count > 0)
                        SimpleTable(col, ["Severity", "Issue", "Rows", "Example rows"], [1.4f, 6, 1, 3],
                            q.Issues.Select(i => new[] { i.Severity.ToString(), i.Message, i.Count == 0 ? "" : Format.Number(i.Count), string.Join(", ", i.ExampleRows) }),
                            firstNumeric: 2, lastNumeric: 2);

                    var s = report.Settings;
                    Section(col, "Definitions and settings");
                    col.Item().Text($"{ReportText.SlaSourceText(s)} SLA clock: {ReportText.SlaClockText(s)}. SLA target for red/amber/green: {Format.Percent(s.SlaTargetPercent)} (amber within 5 points).");
                    SimpleTable(col, ["Priority", "Response target", "Resolution target"], [3, 3, 3],
                        s.SlaTargets.OrderBy(t => t.Priority).Select(t => new[] { t.Priority.Label(), Format.TargetHours(t.ResponseHours, t.TwentyFourSeven), Format.TargetHours(t.ResolutionHours, t.TwentyFourSeven) }),
                        firstNumeric: 99);
                    col.Item().Column(defs =>
                    {
                        defs.Spacing(4);
                        foreach (var t in report.Tiles)
                            defs.Item().Text(text =>
                            {
                                text.Span(t.Name + ": ").SemiBold();
                                text.Span(t.Definition).FontColor(Ink2);
                            });
                    });
                    col.Item().Text(ReportText.Method).FontColor(Ink2).FontSize(8);
                });

                page.Footer().PaddingTop(6).BorderTop(0.5f).BorderColor(Line).Row(row =>
                {
                    row.RelativeItem().Text("Made with ITIL Report Builder").FontColor(Ink2).FontSize(8);
                    row.RelativeItem().AlignRight().Text(t =>
                    {
                        t.DefaultTextStyle(x => x.FontColor(Ink2).FontSize(8));
                        t.Span("Page ");
                        t.CurrentPageNumber();
                        t.Span(" of ");
                        t.TotalPages();
                    });
                });
            });
        });
        doc.WithMetadata(new DocumentMetadata { Title = report.Title, Author = report.Organisation, Creator = "ITIL Report Builder" });
        return doc.GeneratePdf();
    }

    private static void Header(IContainer container, KpiReport r)
    {
        container.BorderBottom(2).BorderColor(Accent).PaddingBottom(6).Column(col =>
        {
            if (r.Organisation.Length > 0) col.Item().Text(r.Organisation.ToUpperInvariant()).FontSize(8).SemiBold().FontColor(Ink2).LetterSpacing(0.05f);
            col.Item().Text(r.Title).FontSize(18).SemiBold();
            col.Item().Text($"Period: {r.PeriodLabel}    Source: {r.SourceName}    Generated {r.GeneratedAt.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)}")
                .FontSize(8).FontColor(Ink2);
        });
    }

    private static void Section(ColumnDescriptor col, string title) =>
        col.Item().PaddingTop(6).Text(title).FontSize(12).SemiBold();

    private static void Tile(IContainer container, KpiTile t)
    {
        container.Background(Panel).Border(0.5f).BorderColor(Line).Padding(7).Column(c =>
        {
            c.Item().Text(t.Name).FontSize(7.5f).SemiBold().FontColor(Ink2);
            c.Item().Text(t.Value).FontSize(16).SemiBold();
            c.Item().Text(t.Detail).FontSize(7.5f).FontColor(Ink2);
            if (t.Rag != Rag.None)
                c.Item().PaddingTop(3).Row(row =>
                {
                    row.ConstantItem(8).Height(8).Background(ReportText.RagColor(t.Rag));
                    row.ConstantItem(4);
                    row.RelativeItem().Text(ReportText.RagLabel(t.Rag)).FontSize(7.5f).SemiBold();
                });
        });
    }

    private static void SimpleTable(ColumnDescriptor col, IReadOnlyList<string> headers, IReadOnlyList<float> widths, IEnumerable<string[]> rows, int firstNumeric, int lastNumeric = int.MaxValue)
    {
        col.Item().Table(table =>
        {
            table.ColumnsDefinition(c => { foreach (var w in widths) c.RelativeColumn(w); });
            table.Header(h =>
            {
                for (var i = 0; i < headers.Count; i++)
                {
                    var numeric = i >= firstNumeric && i <= lastNumeric;
                    var cell = h.Cell().BorderBottom(0.75f).BorderColor("#cfcfcf").PaddingVertical(3).PaddingHorizontal(3);
                    (numeric ? cell.AlignRight() : cell).Text(headers[i]).SemiBold().FontColor(Ink2).FontSize(8);
                }
            });
            foreach (var r in rows)
                for (var i = 0; i < r.Length; i++)
                {
                    var numeric = i >= firstNumeric && i <= lastNumeric;
                    var cell = table.Cell().BorderBottom(0.5f).BorderColor(Line).PaddingVertical(2.5f).PaddingHorizontal(3);
                    (numeric ? cell.AlignRight() : cell).Text(r[i]).FontSize(8);
                }
        });
    }
}
