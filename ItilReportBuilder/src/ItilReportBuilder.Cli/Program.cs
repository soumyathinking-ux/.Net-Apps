using System.Globalization;
using ItilReportBuilder.Core.Export;
using ItilReportBuilder.Core.Import;
using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Mapping;
using ItilReportBuilder.Core.Models;
using ItilReportBuilder.Core.Parsing;
using ItilReportBuilder.Core.Sample;

// itil-report: the same engine as the desktop app, for scheduled or scripted runs
// (Task Scheduler, Power Automate Desktop, a CI job).

return Cli.Run(args);

internal static class Cli
{
    private const string Usage = """
        ITIL Report Builder - command line

        Build a report:
          itil-report <input.csv|input.xlsx> [options]

          --out <folder>             Where to write the report (default: current folder)
          --formats html,pdf,xlsx    Which files to write (default: all three)
          --sheet <name>             Excel sheet to read (default: first non-empty sheet)
          --from <yyyy-mm-dd>        First day of the period (default: earliest ticket)
          --to <yyyy-mm-dd>          Last day of the period (default: latest date in the file)
          --title <text>             Report title
          --org <text>               Organisation name shown on the report
          --date-order auto|dmy|mdy  How to read dates like 03/04/2026 (default: auto)
          --sla-source calc|file     Work SLA out from targets, or use the file's SLA column
          --target <percent>         SLA target for red/amber/green (default: 90)
          --map <Field>=<Column>     Override a column mapping; repeatable.
                                     Fields: Id, Opened, Priority, Status, Category, AssignmentGroup,
                                     Service, Channel, Responded, Resolved, Closed, ReopenCount,
                                     ReassignmentCount, SlaMet

        Make sample data (fictional, example.com only):
          itil-report sample [--out <folder>] [--seed <n>]
        """;

    public static int Run(string[] args)
    {
        try
        {
            if (args.Length == 0 || args[0] is "-h" or "--help" or "/?")
            {
                Console.WriteLine(Usage);
                return args.Length == 0 ? 1 : 0;
            }
            return args[0].Equals("sample", StringComparison.OrdinalIgnoreCase) ? Sample(args[1..]) : Report(args);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or NotSupportedException or ArgumentException or FormatException)
        {
            Console.Error.WriteLine("Error: " + ex.Message);
            return 2;
        }
    }

    private static int Sample(string[] args)
    {
        var opts = Options(args);
        var outDir = Directory.CreateDirectory(opts.GetValueOrDefault("out", ".")).FullName;
        var seed = int.Parse(opts.GetValueOrDefault("seed", "2026"), CultureInfo.InvariantCulture);
        var incidents = SampleDataGenerator.Generate(seed);
        var csv = Path.Combine(outDir, "sample-incidents.csv");
        var xlsx = Path.Combine(outDir, "sample-incidents-alt-headers.xlsx");
        SampleDataGenerator.WriteCsv(incidents, csv);
        SampleDataGenerator.WriteXlsx(SampleDataGenerator.Generate(seed + 1, dailyVolume: 4), xlsx);
        Console.WriteLine($"Wrote {incidents.Count:N0} incidents to {csv}");
        Console.WriteLine($"Wrote a smaller set with different headers to {xlsx}");
        return 0;
    }

    private static int Report(string[] args)
    {
        var input = args[0];
        var opts = Options(args[1..]);

        var table = TableReader.Read(input, opts.GetValueOrDefault("sheet"));
        var auto = ColumnAutoMapper.Map(table);
        var mapping = auto.Mapping;
        foreach (var m in MapOverrides(args))
        {
            if (!Enum.TryParse<TicketField>(m.field, ignoreCase: true, out var field))
                throw new ArgumentException($"Unknown field '{m.field}'.");
            if (ColumnAutoMapper.IndexOf(table, m.column) < 0)
                throw new ArgumentException($"Column '{m.column}' isn't in the file.");
            mapping[field] = m.column;
            if (field == TicketField.SlaMet) mapping.SlaColumnIsBreachFlag = ColumnAutoMapper.Normalize(m.column).Contains("breach");
        }
        mapping.DateOrder = opts.GetValueOrDefault("date-order", "auto").ToLowerInvariant() switch
        {
            "dmy" or "day" or "dayfirst" => DateOrder.DayFirst,
            "mdy" or "month" or "monthfirst" => DateOrder.MonthFirst,
            _ => DateOrder.Auto,
        };

        Console.WriteLine($"Read {table.RowCount:N0} rows from {table.SourceName}");
        Console.WriteLine("Column mapping:");
        foreach (var f in TicketFields.All)
            Console.WriteLine($"  {f.DisplayName,-20} <- {mapping[f.Field] ?? (f.Required ? "MISSING (required)" : "(not mapped)")}");

        var missing = mapping.MissingRequired();
        if (missing.Count > 0)
        {
            Console.Error.WriteLine("Map the missing required fields with --map, e.g. --map Opened=\"Created on\"");
            return 3;
        }

        var import = TicketNormalizer.Normalize(table, mapping);
        var settings = new ReportSettings
        {
            Title = opts.GetValueOrDefault("title", "Incident Management KPI Report"),
            Organisation = opts.GetValueOrDefault("org", ""),
            From = opts.TryGetValue("from", out var f1) ? DateOnly.ParseExact(f1, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null,
            To = opts.TryGetValue("to", out var t1) ? DateOnly.ParseExact(t1, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null,
            SlaTargetPercent = opts.TryGetValue("target", out var tp) ? double.Parse(tp, CultureInfo.InvariantCulture) : 90,
            SlaSource = opts.GetValueOrDefault("sla-source", "calc").StartsWith("file", StringComparison.OrdinalIgnoreCase) && mapping.IsMapped(TicketField.SlaMet)
                ? SlaSource.FromFile : SlaSource.Calculated,
        };
        var report = new KpiCalculator(settings).Calculate(import, table.SourceName);

        Console.WriteLine();
        Console.WriteLine($"{report.Title}  |  {report.PeriodLabel}");
        foreach (var t in report.Tiles)
            Console.WriteLine($"  {t.Name,-28} {t.Value,10}   {t.Detail}{(t.Rag == Rag.None ? "" : $"  [{ReportText.RagLabel(t.Rag)}]")}");
        Console.WriteLine($"  Data quality: {report.Quality.ImportedRows:N0} of {report.Quality.SourceRows:N0} rows used, {report.Quality.Issues.Count} issue type(s)");

        var outDir = Directory.CreateDirectory(opts.GetValueOrDefault("out", ".")).FullName;
        var baseName = $"itil-report-{report.PeriodStart:yyyyMMdd}-{report.PeriodLastDay:yyyyMMdd}";
        var formats = opts.GetValueOrDefault("formats", "html,pdf,xlsx").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.ToLowerInvariant()).ToHashSet();

        Console.WriteLine();
        if (formats.Contains("html")) Write(Path.Combine(outDir, baseName + ".html"), p => HtmlReportExporter.Export(report, p));
        if (formats.Contains("pdf")) Write(Path.Combine(outDir, baseName + ".pdf"), p => PdfReportExporter.Export(report, p));
        if (formats.Contains("xlsx")) Write(Path.Combine(outDir, baseName + ".xlsx"), p => ExcelReportExporter.Export(report, import.Tickets, p));
        return 0;
    }

    private static void Write(string path, Action<string> export)
    {
        export(path);
        Console.WriteLine($"Wrote {path}");
    }

    private static Dictionary<string, string> Options(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) continue;
            var key = args[i][2..];
            if (key == "map") { i++; continue; }
            if (i + 1 >= args.Length) throw new ArgumentException($"--{key} needs a value.");
            result[key] = args[++i];
        }
        return result;
    }

    private static IEnumerable<(string field, string column)> MapOverrides(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] != "--map") continue;
            var parts = args[i + 1].Split('=', 2);
            if (parts.Length != 2) throw new ArgumentException("--map takes Field=Column.");
            yield return (parts[0].Trim(), parts[1].Trim());
        }
    }
}
