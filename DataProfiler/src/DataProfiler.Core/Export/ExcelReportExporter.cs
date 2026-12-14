using ClosedXML.Excel;
using DataProfiler.Core.Insights;
using DataProfiler.Core.Profiling;
using DataProfiler.Core.Values;

namespace DataProfiler.Core.Export;

/// <summary>Writes the profile as an Excel workbook: summary, findings, columns, relationships and trends.</summary>
public static class ExcelReportExporter
{
    private static readonly XLColor Blue = XLColor.FromHtml("#0078D4");
    private static readonly XLColor LightBlue = XLColor.FromHtml("#DEECF9");

    public static void Write(DatasetProfile p, string path)
    {
        using var wb = new XLWorkbook();
        Summary(wb.AddWorksheet("Summary"), p);
        Findings(wb.AddWorksheet("Findings"), p);
        Columns(wb.AddWorksheet("Columns"), p);
        if (p.Correlations.Count > 0 || p.CategoryEffects.Count > 0) Relationships(wb.AddWorksheet("Relationships"), p);
        if (p.Trends.Count > 0) Trends(wb.AddWorksheet("Trends"), p);
        Notes(wb.AddWorksheet("How it was read"), p);
        wb.SaveAs(path);
    }

    private static void Title(IXLWorksheet ws, string title, string subtitle)
    {
        ws.Cell(1, 1).Value = title;
        ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(16).Font.SetFontColor(Blue);
        ws.Cell(2, 1).Value = subtitle;
        ws.Cell(2, 1).Style.Font.SetFontColor(XLColor.FromHtml("#605E5C"));
        ws.Style.Font.FontName = "Segoe UI";
    }

    private static void Header(IXLRange range)
    {
        range.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(Blue);
        range.Style.Alignment.SetWrapText(true);
    }

    private static void Summary(IXLWorksheet ws, DatasetProfile p)
    {
        Title(ws, "Data profile", $"{p.Source} · profiled {p.ProfiledAt:dd MMM yyyy HH:mm}");
        ws.Cell(4, 1).Value = "Executive summary";
        ws.Cell(4, 1).Style.Font.SetBold();
        ws.Cell(5, 1).Value = p.ExecutiveSummary;
        ws.Range(5, 1, 5, 6).Merge().Style.Alignment.SetWrapText(true).Alignment.SetVertical(XLAlignmentVerticalValues.Top);
        ws.Row(5).Height = 110;

        (string, object)[] facts =
        [
            ("Rows in file", p.TotalRows), ("Rows analysed", p.Rows), ("Columns", p.ColumnCount),
            ("Quality score (0-100)", Math.Round(p.Quality.Overall, 1)), ("Grade", p.Quality.Grade),
            ("Completeness", p.Quality.Completeness), ("Validity", p.Quality.Validity), ("Uniqueness", p.Quality.Uniqueness), ("Consistency", p.Quality.Consistency),
            ("Duplicate rows", p.DuplicateRows), ("Critical issues", p.InsightCount(Severity.Critical)), ("Warnings", p.InsightCount(Severity.Warning)),
            ("Business signals", p.InsightCount(Severity.Opportunity)),
        ];
        var r = 7;
        ws.Cell(r, 1).Value = "Measure";
        ws.Cell(r, 2).Value = "Value";
        Header(ws.Range(r, 1, r, 2));
        foreach (var (k, v) in facts)
        {
            r++;
            ws.Cell(r, 1).Value = k;
            ws.Cell(r, 2).Value = XLCellValue.FromObject(v);
            if (k is "Completeness" or "Validity" or "Uniqueness" or "Consistency") ws.Cell(r, 2).Style.NumberFormat.Format = "0.0%";
            else if (v is int or long) ws.Cell(r, 2).Style.NumberFormat.Format = "#,##0";
        }
        ws.Column(1).Width = 26;
        ws.Column(2).Width = 18;
        for (var c = 3; c <= 6; c++) ws.Column(c).Width = 18;
    }

    private static void Findings(IXLWorksheet ws, DatasetProfile p)
    {
        Title(ws, "Findings", "Ordered by importance");
        string[] h = ["Severity", "Area", "Finding", "Detail", "Recommendation", "Columns"];
        for (var i = 0; i < h.Length; i++) ws.Cell(4, i + 1).Value = h[i];
        Header(ws.Range(4, 1, 4, h.Length));
        var r = 4;
        foreach (var ins in p.Insights)
        {
            r++;
            ws.Cell(r, 1).Value = ins.SeverityLabel;
            ws.Cell(r, 2).Value = ins.AreaLabel;
            ws.Cell(r, 3).Value = ins.Title;
            ws.Cell(r, 4).Value = ins.Detail;
            ws.Cell(r, 5).Value = ins.Recommendation;
            ws.Cell(r, 6).Value = string.Join(", ", ins.Columns);
            var color = ins.Severity switch
            {
                Severity.Critical => "#FDE7E9",
                Severity.Warning => "#FFF4CE",
                Severity.Opportunity => "#DEECF9",
                Severity.Good => "#DFF6DD",
                _ => "#F3F2F1",
            };
            ws.Cell(r, 1).Style.Fill.SetBackgroundColor(XLColor.FromHtml(color));
        }
        ws.Range(5, 3, Math.Max(5, r), 5).Style.Alignment.SetWrapText(true);
        ws.Range(5, 1, Math.Max(5, r), 6).Style.Alignment.SetVertical(XLAlignmentVerticalValues.Top);
        ws.Column(1).Width = 16; ws.Column(2).Width = 14; ws.Column(3).Width = 40; ws.Column(4).Width = 60; ws.Column(5).Width = 50; ws.Column(6).Width = 24;
        ws.SheetView.FreezeRows(4);
    }

    private static void Columns(IXLWorksheet ws, DatasetProfile p)
    {
        Title(ws, "Columns", "One row per column");
        string[] h = ["Column", "Type", "Missing", "Missing %", "Distinct", "Invalid", "Min", "Max", "Mean", "Median", "Std dev", "Outliers", "Top values"];
        for (var i = 0; i < h.Length; i++) ws.Cell(4, i + 1).Value = h[i];
        Header(ws.Range(4, 1, 4, h.Length));
        var r = 4;
        foreach (var c in p.Columns)
        {
            r++;
            ws.Cell(r, 1).Value = c.Name;
            ws.Cell(r, 2).Value = c.TypeLabel;
            ws.Cell(r, 3).Value = c.Missing;
            ws.Cell(r, 4).Value = c.MissingShare;
            ws.Cell(r, 4).Style.NumberFormat.Format = "0.0%";
            ws.Cell(r, 5).Value = c.Distinct;
            ws.Cell(r, 6).Value = c.Invalid;
            if (c.Numeric is { } n)
            {
                ws.Cell(r, 7).Value = n.Min; ws.Cell(r, 8).Value = n.Max; ws.Cell(r, 9).Value = n.Mean;
                ws.Cell(r, 10).Value = n.Median; ws.Cell(r, 11).Value = n.StdDev; ws.Cell(r, 12).Value = n.Outliers;
                ws.Range(r, 7, r, 11).Style.NumberFormat.Format = "#,##0.##";
            }
            else if (c.Dates is { } d)
            {
                ws.Cell(r, 7).Value = d.Min; ws.Cell(r, 8).Value = d.Max;
                ws.Range(r, 7, r, 8).Style.DateFormat.Format = "dd-mmm-yyyy";
            }
            ws.Cell(r, 13).Value = string.Join(" · ", c.TopValues.Take(5).Select(t => $"{t.Value} ({t.Count:N0})"));
        }
        ws.Columns(1, 12).AdjustToContents(4, r);
        ws.Column(13).Width = 70;
        ws.SheetView.FreezeRows(4);
        if (r > 4) ws.Range(4, 1, r, h.Length).SetAutoFilter();
    }

    private static void Relationships(IXLWorksheet ws, DatasetProfile p)
    {
        Title(ws, "Relationships", "Correlations between numbers, and how numbers differ by category");
        ws.Cell(4, 1).Value = "Column A"; ws.Cell(4, 2).Value = "Column B"; ws.Cell(4, 3).Value = "Correlation (r)"; ws.Cell(4, 4).Value = "Strength"; ws.Cell(4, 5).Value = "Rows";
        Header(ws.Range(4, 1, 4, 5));
        var r = 4;
        foreach (var c in p.Correlations.Take(200))
        {
            r++;
            ws.Cell(r, 1).Value = c.ColumnA; ws.Cell(r, 2).Value = c.ColumnB; ws.Cell(r, 3).Value = Math.Round(c.R, 3);
            ws.Cell(r, 4).Value = c.Strength; ws.Cell(r, 5).Value = c.Pairs;
        }
        r += 2;
        ws.Cell(r, 1).Value = "Category"; ws.Cell(r, 2).Value = "Measure"; ws.Cell(r, 3).Value = "Effect size (η²)";
        ws.Cell(r, 4).Value = "Highest group"; ws.Cell(r, 5).Value = "Highest average"; ws.Cell(r, 6).Value = "Lowest group"; ws.Cell(r, 7).Value = "Lowest average";
        Header(ws.Range(r, 1, r, 7));
        foreach (var e in p.CategoryEffects)
        {
            r++;
            ws.Cell(r, 1).Value = e.Category; ws.Cell(r, 2).Value = e.Measure; ws.Cell(r, 3).Value = Math.Round(e.EtaSquared, 3);
            ws.Cell(r, 4).Value = e.HighestGroup; ws.Cell(r, 5).Value = e.HighestMean; ws.Cell(r, 6).Value = e.LowestGroup; ws.Cell(r, 7).Value = e.LowestMean;
            ws.Range(r, 5, r, 7).Style.NumberFormat.Format = "#,##0.##";
        }
        ws.Columns().AdjustToContents(4, r);
    }

    private static void Trends(IXLWorksheet ws, DatasetProfile p)
    {
        Title(ws, "Trends", $"By month of {p.Trends[0].DateColumn}");
        ws.Cell(4, 1).Value = "Month";
        for (var i = 0; i < p.Trends.Count; i++) ws.Cell(4, i + 2).Value = p.Trends[i].Label;
        Header(ws.Range(4, 1, 4, p.Trends.Count + 1));
        var months = p.Trends.SelectMany(t => t.Points.Select(pt => pt.Month)).Distinct().OrderBy(m => m).ToList();
        var r = 4;
        foreach (var m in months)
        {
            r++;
            ws.Cell(r, 1).Value = m;
            ws.Cell(r, 1).Style.DateFormat.Format = "mmm yyyy";
            for (var i = 0; i < p.Trends.Count; i++)
            {
                var pt = p.Trends[i].Points.FirstOrDefault(x => x.Month == m);
                if (pt is not null) ws.Cell(r, i + 2).Value = Math.Round(pt.Value, 2);
            }
        }
        ws.Range(5, 2, Math.Max(5, r), p.Trends.Count + 1).Style.NumberFormat.Format = "#,##0.##";
        ws.Columns().AdjustToContents(4, r);
        ws.Column(1).Width = 14;
    }

    private static void Notes(IXLWorksheet ws, DatasetProfile p)
    {
        Title(ws, "How the file was read", $"{p.Format} · {p.Source}");
        var r = 3;
        foreach (var n in p.LoadNotes)
        {
            r++;
            ws.Cell(r, 1).Value = "• " + n;
        }
        r += 2;
        ws.Cell(r, 1).Value = "Made with Data Profiler · © 2026 Soumyadeep Sarkar";
        ws.Cell(r, 1).Style.Font.SetFontColor(XLColor.FromHtml("#605E5C"));
        ws.Column(1).Width = 110;
    }
}
