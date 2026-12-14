using ClosedXML.Excel;
using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Models;

namespace ItilReportBuilder.Core.Export;

/// <summary>
/// An .xlsx workbook: one sheet per section as real Excel tables, plus the
/// cleaned ticket list with each ticket's SLA result, ready for a pivot.
/// </summary>
public static class ExcelReportExporter
{
    private static readonly XLColor Accent = XLColor.FromHtml("#257de0");
    private static readonly XLColor Green = XLColor.FromHtml("#d8f3dc");
    private static readonly XLColor Amber = XLColor.FromHtml("#fff1cc");
    private static readonly XLColor Red = XLColor.FromHtml("#fde2e2");

    public static void Export(KpiReport report, IReadOnlyList<Ticket> tickets, string path)
    {
        using var wb = new XLWorkbook();
        wb.Properties.Title = report.Title;
        wb.Properties.Author = "ITIL Report Builder";

        Summary(wb, report);
        SlaSheet(wb, report);
        foreach (var b in report.Breakdowns.Where(b => b.Dimension != KpiCalculator.DimPriority)) BreakdownSheet(wb, report, b);
        TrendSheet(wb, report);
        AgingSheet(wb, report);
        QualitySheet(wb, report);
        TicketSheet(wb, report, tickets);
        SettingsSheet(wb, report);

        wb.SaveAs(path);
    }

    private static void Summary(XLWorkbook wb, KpiReport r)
    {
        var ws = wb.AddWorksheet("Summary");
        ws.ShowGridLines = false;
        ws.Cell("A1").Value = r.Title;
        ws.Cell("A1").Style.Font.SetFontSize(18).Font.SetBold();
        var row = 2;
        if (r.Organisation.Length > 0) ws.Cell(row++, 1).Value = r.Organisation;
        ws.Cell(row++, 1).Value = $"Period: {r.PeriodLabel}";
        ws.Cell(row++, 1).Value = $"Source: {r.SourceName}";
        ws.Cell(row++, 1).Value = $"Generated: {r.GeneratedAt:yyyy-MM-dd HH:mm}";
        ws.Range(2, 1, row - 1, 1).Style.Font.SetFontColor(XLColor.FromHtml("#666666"));

        row++;
        ws.Cell(row, 1).Value = "Key measures";
        ws.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(13);
        row++;
        var start = row;
        string[] headers = ["Measure", "Value", "Detail", "Status", "Definition"];
        for (var i = 0; i < headers.Length; i++) ws.Cell(row, i + 1).Value = headers[i];
        foreach (var t in r.Tiles)
        {
            row++;
            ws.Cell(row, 1).Value = t.Name;
            ws.Cell(row, 2).Value = t.Value;
            ws.Cell(row, 3).Value = t.Detail;
            ws.Cell(row, 4).Value = ReportText.RagLabel(t.Rag);
            ws.Cell(row, 5).Value = t.Definition;
            var fill = t.Rag switch { Rag.Green => Green, Rag.Amber => Amber, Rag.Red => Red, _ => null };
            if (fill is not null) ws.Cell(row, 4).Style.Fill.SetBackgroundColor(fill);
        }
        var table = ws.Range(start, 1, row, 5).CreateTable("KeyMeasures");
        table.Theme = XLTableTheme.TableStyleLight9;
        ws.Column(2).Style.Font.SetBold();
        ws.Column(5).Width = 90;
        ws.Column(5).Style.Alignment.SetWrapText();

        row += 2;
        ws.Cell(row, 1).Value = "Executive summary";
        ws.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(13);
        foreach (var h in r.Highlights)
        {
            row++;
            ws.Cell(row, 1).Value = "• " + h;
        }
        ws.Columns(1, 4).AdjustToContents(1, start + r.Tiles.Count + 1);
        ws.Column(1).Width = Math.Max(ws.Column(1).Width, 30);
    }

    private static void SlaSheet(XLWorkbook wb, KpiReport r)
    {
        var ws = wb.AddWorksheet("SLA by priority");
        string[] headers = ["Priority", "Response target", "Resolution target", "Opened", "Resolved", "Response SLA %", "Resolution SLA %", "Median resolve (h)", "Open past target"];
        WriteHeader(ws, headers);
        var row = 1;
        foreach (var p in r.SlaByPriority)
        {
            row++;
            ws.Cell(row, 1).Value = p.Priority.Label();
            ws.Cell(row, 2).Value = p.ResponseTarget;
            ws.Cell(row, 3).Value = p.ResolutionTarget;
            ws.Cell(row, 4).Value = p.Opened;
            ws.Cell(row, 5).Value = p.Resolved;
            SetNullable(ws.Cell(row, 6), p.ResponseSlaPercent);
            SetNullable(ws.Cell(row, 7), p.ResolutionSlaPercent);
            SetNullable(ws.Cell(row, 8), p.MttrMedianHours, 1);
            ws.Cell(row, 9).Value = p.OpenPastTarget;
        }
        Finish(ws, "SlaByPriority", row, headers.Length);
        SlaColours(ws, r, 2, row, [6, 7]);
    }

    private static void BreakdownSheet(XLWorkbook wb, KpiReport r, Breakdown b)
    {
        var ws = wb.AddWorksheet(SheetName("By " + b.Dimension.ToLowerInvariant()));
        string[] headers = [b.Dimension, "Opened", "Share %", "Resolved", "Open at end", "Median resolve (h)", "Resolution SLA %", "Response SLA %"];
        WriteHeader(ws, headers);
        var row = 1;
        foreach (var x in b.Rows)
        {
            row++;
            ws.Cell(row, 1).Value = x.Name;
            ws.Cell(row, 2).Value = x.Opened;
            ws.Cell(row, 3).Value = x.SharePercent;
            ws.Cell(row, 4).Value = x.Resolved;
            ws.Cell(row, 5).Value = x.Backlog;
            SetNullable(ws.Cell(row, 6), x.MttrMedianHours, 1);
            SetNullable(ws.Cell(row, 7), x.ResolutionSlaPercent);
            SetNullable(ws.Cell(row, 8), x.ResponseSlaPercent);
        }
        Finish(ws, "By" + new string(b.Dimension.Where(char.IsLetter).ToArray()), row, headers.Length);
        if (row > 1) ws.Range(2, 2, row, 2).AddConditionalFormat().DataBar(Accent).LowestValue().HighestValue();
        SlaColours(ws, r, 2, row, [7, 8]);
    }

    private static void TrendSheet(XLWorkbook wb, KpiReport r)
    {
        var ws = wb.AddWorksheet("Trend");
        string[] headers = ["Period", "Start", "End", "Opened", "Resolved", "Backlog at end", "Resolution SLA %", "Median resolve (h)"];
        WriteHeader(ws, headers);
        var row = 1;
        foreach (var p in r.Trend)
        {
            row++;
            ws.Cell(row, 1).Value = p.Label;
            ws.Cell(row, 2).Value = p.Start;
            ws.Cell(row, 3).Value = p.End.AddDays(-1);
            ws.Cell(row, 4).Value = p.Opened;
            ws.Cell(row, 5).Value = p.Resolved;
            ws.Cell(row, 6).Value = p.BacklogAtEnd;
            SetNullable(ws.Cell(row, 7), p.ResolutionSlaPercent);
            SetNullable(ws.Cell(row, 8), p.MttrMedianHours, 1);
        }
        ws.Range(2, 2, Math.Max(2, row), 3).Style.DateFormat.Format = "yyyy-mm-dd";
        Finish(ws, "Trend", row, headers.Length);
        SlaColours(ws, r, 2, row, [7]);
    }

    private static void AgingSheet(XLWorkbook wb, KpiReport r)
    {
        var ws = wb.AddWorksheet("Backlog aging");
        var priorities = r.Aging.SelectMany(a => a.ByPriority.Keys).Distinct().OrderBy(p => p == Priority.Unknown ? 99 : (int)p).ToList();
        var headers = new List<string> { "Age" };
        headers.AddRange(priorities.Select(p => p.Short()));
        headers.Add("Total");
        WriteHeader(ws, headers);
        var row = 1;
        foreach (var a in r.Aging)
        {
            row++;
            ws.Cell(row, 1).Value = a.Label;
            for (var i = 0; i < priorities.Count; i++)
                ws.Cell(row, i + 2).Value = a.ByPriority.TryGetValue(priorities[i], out var n) ? n : 0;
            ws.Cell(row, priorities.Count + 2).Value = a.Count;
        }
        Finish(ws, "BacklogAging", row, headers.Count);
    }

    private static void QualitySheet(XLWorkbook wb, KpiReport r)
    {
        var ws = wb.AddWorksheet("Data quality");
        var q = r.Quality;
        ws.Cell("A1").Value = "Rows in file"; ws.Cell("B1").Value = q.SourceRows;
        ws.Cell("A2").Value = "Rows imported"; ws.Cell("B2").Value = q.ImportedRows;
        ws.Cell("A3").Value = "Rows skipped"; ws.Cell("B3").Value = q.SkippedRows;
        ws.Cell("A4").Value = "Clean rows %"; ws.Cell("B4").Value = q.Score;
        ws.Cell("A5").Value = "Dates read as"; ws.Cell("B5").Value = q.DateOrderUsed;
        ws.Range("A1:A5").Style.Font.SetBold();
        var start = 7;
        string[] headers = ["Severity", "Issue", "Rows", "Example rows"];
        for (var i = 0; i < headers.Length; i++) ws.Cell(start, i + 1).Value = headers[i];
        var row = start;
        foreach (var i in q.Issues)
        {
            row++;
            ws.Cell(row, 1).Value = i.Severity.ToString();
            ws.Cell(row, 2).Value = i.Message;
            ws.Cell(row, 3).Value = i.Count;
            ws.Cell(row, 4).Value = string.Join(", ", i.ExampleRows);
        }
        if (row == start) { row++; ws.Cell(row, 2).Value = "No problems found."; }
        ws.Range(start, 1, row, 4).CreateTable("DataQuality").Theme = XLTableTheme.TableStyleLight9;
        ws.Columns().AdjustToContents();
        ws.Column(2).Width = Math.Min(ws.Column(2).Width, 90);
    }

    private static void TicketSheet(XLWorkbook wb, KpiReport r, IReadOnlyList<Ticket> tickets)
    {
        var ws = wb.AddWorksheet("Tickets");
        var calc = new KpiCalculator(r.Settings);
        string[] headers = ["Ticket ID", "Opened", "Priority", "Status", "Category", "Assignment group", "Service", "Channel", "First response", "Resolved", "Closed",
            "Response (h)", "Resolution (h)", "Reopen count", "Reassignment count", "Response SLA", "Resolution SLA", "In period", "Open at period end", "Source row"];
        WriteHeader(ws, headers);
        var row = 1;
        foreach (var t in tickets.OrderBy(t => t.Opened))
        {
            row++;
            ws.Cell(row, 1).Value = t.Id;
            ws.Cell(row, 2).Value = t.Opened;
            ws.Cell(row, 3).Value = t.Priority.Short();
            ws.Cell(row, 4).Value = t.Status.ToString();
            ws.Cell(row, 5).Value = t.Category;
            ws.Cell(row, 6).Value = t.AssignmentGroup;
            ws.Cell(row, 7).Value = t.Service;
            ws.Cell(row, 8).Value = t.Channel;
            SetDate(ws.Cell(row, 9), t.Responded);
            SetDate(ws.Cell(row, 10), t.Resolved);
            SetDate(ws.Cell(row, 11), t.Closed);
            SetNullable(ws.Cell(row, 12), t.ResponseTime?.TotalHours, 2);
            SetNullable(ws.Cell(row, 13), t.ResolutionTime?.TotalHours, 2);
            if (t.ReopenCount is { } ro) ws.Cell(row, 14).Value = ro;
            if (t.ReassignmentCount is { } ra) ws.Cell(row, 15).Value = ra;
            ws.Cell(row, 16).Value = Outcome(t.IsCancelled ? null : calc.ResponseMet(t, r.PeriodEnd), t.IsCancelled);
            ws.Cell(row, 17).Value = Outcome(t.IsCancelled || t.EffectiveResolved is null ? null : calc.ResolutionMet(t), t.IsCancelled);
            ws.Cell(row, 18).Value = t.Opened >= r.PeriodStart && t.Opened < r.PeriodEnd ? "Yes" : "No";
            ws.Cell(row, 19).Value = KpiCalculator.BacklogAt([t], r.PeriodEnd).Any() ? "Yes" : "No";
            ws.Cell(row, 20).Value = t.SourceRow;
        }
        var dateCols = new[] { 2, 9, 10, 11 };
        foreach (var c in dateCols) ws.Column(c).Style.DateFormat.Format = "yyyy-mm-dd hh:mm";
        Finish(ws, "Tickets", row, headers.Length);
        ws.SheetView.FreezeRows(1);
    }

    private static void SettingsSheet(XLWorkbook wb, KpiReport r)
    {
        var ws = wb.AddWorksheet("Settings");
        var s = r.Settings;
        string[] headers = ["Priority", "Response target (h)", "Resolution target (h)", "Clock"];
        WriteHeader(ws, headers);
        var row = 1;
        foreach (var t in s.SlaTargets.OrderBy(t => t.Priority))
        {
            row++;
            ws.Cell(row, 1).Value = t.Priority.Label();
            ws.Cell(row, 2).Value = t.ResponseHours;
            ws.Cell(row, 3).Value = t.ResolutionHours;
            ws.Cell(row, 4).Value = t.TwentyFourSeven ? "24x7" : "Business hours";
        }
        Finish(ws, "SlaTargets", row, headers.Length);
        row += 2;
        ws.Cell(row++, 1).Value = ReportText.SlaSourceText(s);
        ws.Cell(row++, 1).Value = "SLA clock: " + ReportText.SlaClockText(s);
        ws.Cell(row++, 1).Value = $"SLA target for red/amber/green: {s.SlaTargetPercent}%";
        ws.Cell(row, 1).Value = ReportText.Method;
    }

    // ---------- helpers ----------

    private static string Outcome(bool? met, bool cancelled) => cancelled ? "Cancelled" : met switch { true => "Met", false => "Breached", null => "" };

    private static void WriteHeader(IXLWorksheet ws, IReadOnlyList<string> headers)
    {
        for (var i = 0; i < headers.Count; i++) ws.Cell(1, i + 1).Value = headers[i];
    }

    private static void Finish(IXLWorksheet ws, string tableName, int lastRow, int columns)
    {
        if (lastRow < 2)
        {
            ws.Cell(2, 1).Value = "(none)";
            lastRow = 2;
        }
        var table = ws.Range(1, 1, lastRow, columns).CreateTable(tableName);
        table.Theme = XLTableTheme.TableStyleMedium2;
        ws.Columns(1, columns).AdjustToContents(1, Math.Min(lastRow, 500));
        foreach (var col in ws.Columns(1, columns)) if (col.Width > 60) col.Width = 60;
    }

    private static void SetNullable(IXLCell cell, double? value, int decimals = 1)
    {
        if (value is { } v) cell.Value = Math.Round(v, decimals);
    }

    private static void SetDate(IXLCell cell, DateTime? value)
    {
        if (value is { } v) cell.Value = v;
    }

    private static void SlaColours(IXLWorksheet ws, KpiReport r, int firstRow, int lastRow, int[] columns)
    {
        if (lastRow < firstRow) return;
        var target = r.Settings.SlaTargetPercent;
        foreach (var c in columns)
        {
            var range = ws.Range(firstRow, c, lastRow, c);
            var a = ws.Cell(firstRow, c).Address.ToStringRelative();
            var t = target.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var amber = (target - 5).ToString(System.Globalization.CultureInfo.InvariantCulture);
            // ISNUMBER keeps blank (n/a) cells uncoloured.
            range.AddConditionalFormat().WhenIsTrue($"=AND(ISNUMBER({a}),{a}>={t})").Fill.SetBackgroundColor(Green);
            range.AddConditionalFormat().WhenIsTrue($"=AND(ISNUMBER({a}),{a}<{t},{a}>={amber})").Fill.SetBackgroundColor(Amber);
            range.AddConditionalFormat().WhenIsTrue($"=AND(ISNUMBER({a}),{a}<{amber})").Fill.SetBackgroundColor(Red);
        }
    }

    private static string SheetName(string name)
    {
        var clean = new string(name.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray());
        return clean.Length > 31 ? clean[..31] : clean;
    }
}
