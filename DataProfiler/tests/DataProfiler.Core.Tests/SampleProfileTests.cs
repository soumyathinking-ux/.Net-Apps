using DataProfiler.Core.Export;
using DataProfiler.Core.Import;
using DataProfiler.Core.Insights;
using DataProfiler.Core.Profiling;
using DataProfiler.Core.Samples;

namespace DataProfiler.Core.Tests;

/// <summary>Generates the made-up sample files once and profiles each of them.</summary>
public sealed class SampleFixture : IDisposable
{
    public static readonly DateTime Today = new(2026, 12, 14);
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "dp-tests-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, DatasetProfile> _profiles = new();
    private readonly object _gate = new();

    public SampleFixture() => SampleFiles.WriteAll(Folder);

    public DatasetProfile Profile(string file)
    {
        lock (_gate)
        {
            if (!_profiles.TryGetValue(file, out var p))
                _profiles[file] = p = DatasetProfiler.Profile(FileLoader.Load(Path.Combine(Folder, file)), Today);
            return p;
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(Folder, true); } catch (IOException) { }
    }
}

public class SampleProfileTests(SampleFixture f) : IClassFixture<SampleFixture>
{
    private static Insight? Find(DatasetProfile p, string titlePart) =>
        p.Insights.FirstOrDefault(i => i.Title.Contains(titlePart, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Every_sample_file_loads_and_profiles()
    {
        foreach (var s in SampleFiles.All)
        {
            var p = f.Profile(s.FileName);
            Assert.True(p.Rows > 0, s.FileName);
            Assert.NotEmpty(p.Insights);
            Assert.False(string.IsNullOrWhiteSpace(p.ExecutiveSummary));
        }
    }

    [Fact]
    public void Sales_finds_the_header_below_the_title_lines()
    {
        var p = f.Profile("sales-messy.csv");
        Assert.Equal("Order ID", p.Columns[0].Name);
        Assert.Contains(p.LoadNotes, n => n.Contains("above the header"));
    }

    [Fact]
    public void Sales_reads_indian_amounts_as_rupees()
    {
        var amount = f.Profile("sales-messy.csv").Column("Amount")!;
        Assert.Equal(ColumnRole.Currency, amount.Role);
        Assert.Equal("₹", amount.Currency);
        Assert.Equal(9, amount.Invalid);
    }

    [Fact]
    public void Sales_flags_the_planted_problems()
    {
        var p = f.Profile("sales-messy.csv");
        Assert.Equal(45, p.DuplicateRows);
        Assert.NotNull(Find(p, "Order ID repeats"));
        Assert.NotNull(Find(p, "Region spells the same value differently"));
        Assert.NotNull(Find(p, "in the future"));
        Assert.NotNull(Find(p, "hides"));
        Assert.True(p.Quality.Overall < 90, "a deliberately messy file must not score as excellent");
    }

    [Fact]
    public void Sales_explains_the_march_2026_dip_by_region_east()
    {
        var p = f.Profile("sales-messy.csv");
        var dip = p.Insights.First(i => i.Area == InsightArea.Trend && i.Title.Contains("fell"));
        Assert.Contains("Mar 2026", dip.Title);
        Assert.Contains("Region = \"East\"", dip.Detail);
    }

    [Fact]
    public void Future_typo_dates_do_not_stretch_the_period()
    {
        var p = f.Profile("sales-messy.csv");
        var d = p.Column("Order Date")!.Dates!;
        Assert.True(d.Max.Year > 2026);
        Assert.Equal(2026, d.CoreMax.Year);
        Assert.Contains("to Nov 2026", p.ExecutiveSummary);
        Assert.Null(Find(p, "No rows at all"));
    }

    [Fact]
    public void Unit_price_is_averaged_not_summed()
    {
        var p = f.Profile("sales-messy.csv");
        Assert.Equal("Sum", p.Trends.First(t => t.Measure == "Amount").Aggregation);
        var unit = p.Trends.FirstOrDefault(t => t.Measure == "Unit Price");
        if (unit is not null) Assert.Equal("Average", unit.Aggregation);
    }

    [Fact]
    public void Excel_roster_fills_merged_department_cells_and_skips_formula_errors()
    {
        var p = f.Profile("employee-roster.xlsx");
        var dept = p.Column("Department")!;
        Assert.Equal(0, dept.Missing);
        Assert.Contains(p.LoadNotes, n => n.Contains("merged"));
        Assert.Contains(p.LoadNotes, n => n.Contains("formula error"));
        Assert.Equal("₹", p.Column("Annual CTC")!.Currency);
    }

    [Fact]
    public void Us_tickets_file_is_read_as_windows_1252_with_month_first_dates()
    {
        var p = f.Profile("support-tickets-us.csv");
        Assert.Contains(p.LoadNotes, n => n.Contains("1252"));
        Assert.Contains(p.LoadNotes, n => n.Contains("semicolons"));
        Assert.Equal(Values.DateOrder.MonthFirst, p.Column("Opened")!.Dates!.OrderUsed);
        Assert.NotNull(Find(p, "move in opposite directions"));
    }

    [Fact]
    public void Json_customers_are_found_under_the_wrapper_and_flattened()
    {
        var p = f.Profile("customers.json");
        Assert.Contains(p.Columns, c => c.Name == "address.city");
        Assert.Equal(ColumnRole.Email, p.Column("email")!.Role);
        Assert.Equal(ColumnRole.Flag, p.Column("active")!.Role);
    }

    [Fact]
    public void Xml_inventory_reads_attributes_and_children()
    {
        var p = f.Profile("inventory.xml");
        Assert.Contains(p.Columns, c => c.Name == "sku");
        Assert.Contains(p.Columns, c => c.Name == "stock.on_hand");
        Assert.Equal(800, p.Rows);
    }

    [Fact]
    public void Parquet_sensor_file_is_sampled_evenly_and_the_fault_code_is_spotted()
    {
        var p = f.Profile("sensor-readings.parquet");
        Assert.Equal(300_000, p.TotalRows);
        Assert.Equal(250_000, p.Rows);
        Assert.True(p.IsSampled);
        Assert.NotNull(Find(p, "as a code"));
    }

    [Fact]
    public void Exports_write_html_excel_and_json()
    {
        var p = f.Profile("sales-messy.csv");
        var dir = Path.Combine(f.Folder, "out");
        Directory.CreateDirectory(dir);
        HtmlReportExporter.Write(p, Path.Combine(dir, "r.html"));
        ExcelReportExporter.Write(p, Path.Combine(dir, "r.xlsx"));
        JsonReportExporter.Write(p, Path.Combine(dir, "r.json"));

        var html = File.ReadAllText(Path.Combine(dir, "r.html"));
        Assert.Contains("<svg", html);
        Assert.Contains("All rights reserved", html);
        Assert.Contains("Order ID repeats", html);
        Assert.DoesNotContain("<script", html);

        using var wb = new ClosedXML.Excel.XLWorkbook(Path.Combine(dir, "r.xlsx"));
        Assert.Contains(wb.Worksheets, w => w.Name == "Findings");

        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "r.json")));
        Assert.True(doc.RootElement.TryGetProperty("insights", out _) || doc.RootElement.TryGetProperty("Insights", out _));
    }
}
