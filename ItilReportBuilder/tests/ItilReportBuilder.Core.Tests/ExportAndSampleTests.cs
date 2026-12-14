using System.Text;
using ClosedXML.Excel;
using ItilReportBuilder.Core.Export;
using ItilReportBuilder.Core.Import;
using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Mapping;
using ItilReportBuilder.Core.Parsing;
using ItilReportBuilder.Core.Sample;

namespace ItilReportBuilder.Core.Tests;

public class ExporterTests
{
    private static (KpiReport report, ImportResult import) Build(string title = "Weekly incident report")
    {
        var import = TestData.Import(TestData.HandChecked, out _);
        var settings = TestData.MarchWeek();
        settings.Title = title;
        settings.Organisation = "Example Ltd";
        return (new KpiCalculator(settings).Calculate(import, "hand-checked.csv", new DateTime(2026, 3, 7, 9, 0, 0)), import);
    }

    [Fact]
    public void Html_is_self_contained_and_escapes_text()
    {
        var (report, _) = Build("<script>alert(1)</script> & co");
        var html = HtmlReportExporter.Render(report);
        Assert.StartsWith("<!DOCTYPE html>", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt; &amp; co", html);
        Assert.DoesNotContain("http://", html.Replace("http://www.w3.org/2000/svg", ""));
        Assert.Contains("<svg", html);
        Assert.Contains("75.0%", html);
    }

    [Fact]
    public void Pdf_is_a_pdf()
    {
        var (report, _) = Build();
        var bytes = PdfReportExporter.Render(report);
        Assert.True(bytes.Length > 10_000);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
    }

    [Fact]
    public void Excel_has_the_expected_sheets_and_one_row_per_ticket()
    {
        var (report, import) = Build();
        var path = TestData.TempFile(".xlsx");
        try
        {
            ExcelReportExporter.Export(report, import.Tickets, path);
            using var wb = new XLWorkbook(path);
            var names = wb.Worksheets.Select(w => w.Name).ToList();
            Assert.Contains("Summary", names);
            Assert.Contains("SLA by priority", names);
            Assert.Contains("Trend", names);
            Assert.Contains("Data quality", names);
            Assert.Contains("Tickets", names);
            Assert.Contains("Settings", names);
            var tickets = wb.Worksheet("Tickets");
            Assert.Equal(import.Tickets.Count + 1, tickets.LastRowUsed()!.RowNumber());
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class SampleDataTests
{
    [Fact]
    public void Is_repeatable_for_the_same_seed()
    {
        var a = SampleDataGenerator.Generate(seed: 7);
        var b = SampleDataGenerator.Generate(seed: 7);
        Assert.Equal(a.Count, b.Count);
        Assert.Equal(a[0], b[0]);
        Assert.Equal(a[^1], b[^1]);
    }

    [Fact]
    public void Only_uses_example_dot_com_addresses()
    {
        var path = TestData.TempFile(".csv");
        try
        {
            SampleDataGenerator.WriteCsv(SampleDataGenerator.Generate(), path);
            var text = File.ReadAllText(path);
            var emails = System.Text.RegularExpressions.Regex.Matches(text, @"[\w.+-]+@[\w-]+(\.[\w-]+)+").Select(m => m.Value).ToList();
            Assert.NotEmpty(emails);
            Assert.All(emails, e => Assert.EndsWith("@example.com", e));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Csv_sample_runs_end_to_end_and_reports_its_planted_errors()
    {
        var path = TestData.TempFile(".csv");
        try
        {
            SampleDataGenerator.WriteCsv(SampleDataGenerator.Generate(), path);
            var table = TableReader.Read(path);
            var auto = ColumnAutoMapper.Map(table);
            Assert.Empty(auto.Mapping.MissingRequired());
            Assert.Equal(DateOrder.DayFirst, auto.DateOrder.Order);

            var import = TicketNormalizer.Normalize(table, auto.Mapping);
            Assert.Equal(4, import.Quality.SkippedRows); // two blank opened dates, two duplicate IDs
            Assert.Contains(import.Quality.Issues, i => i.Severity == IssueSeverity.Warning);

            var report = new KpiCalculator(new ReportSettings()).Calculate(import, table.SourceName);
            Assert.Equal("Monthly", report.TrendGranularity);
            Assert.InRange(report.Summary.ResolutionSlaPercent!.Value, 60, 99);
            Assert.InRange(report.Summary.ResponseSlaPercent!.Value, 60, 100);
            Assert.True(report.Summary.Opened > 1000);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Xlsx_sample_with_different_headers_maps_every_field()
    {
        var path = TestData.TempFile(".xlsx");
        try
        {
            SampleDataGenerator.WriteXlsx(SampleDataGenerator.Generate(seed: 3, dailyVolume: 2), path);
            var table = TableReader.Read(path);
            var auto = ColumnAutoMapper.Map(table);
            Assert.Equal(14, auto.Mapping.Columns.Count);
            Assert.True(auto.Mapping.SlaColumnIsBreachFlag);
            var import = TicketNormalizer.Normalize(table, auto.Mapping);
            Assert.Equal(table.RowCount, import.Quality.ImportedRows);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
