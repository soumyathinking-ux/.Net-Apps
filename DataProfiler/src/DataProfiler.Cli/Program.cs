using DataProfiler.Core.Export;
using DataProfiler.Core.Import;
using DataProfiler.Core.Profiling;
using DataProfiler.Core.Samples;

// dataprofile <file> [--out folder] [--sheet name] [--max-rows n]
// dataprofile --samples <folder>
if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("""
        Data Profiler - command line
          dataprofile <file> [--out <folder>] [--sheet <name>] [--max-rows <n>]
              Profiles a CSV, Excel, JSON, XML or Parquet file and writes an HTML report,
              an Excel workbook and a JSON profile to the output folder.
          dataprofile --samples <folder>
              Writes the made-up sample files to a folder.
        """);
    return 0;
}

if (args[0] == "--samples")
{
    var folder = args.Length > 1 ? args[1] : "samples";
    SampleFiles.WriteAll(folder);
    Console.WriteLine($"Sample files written to {Path.GetFullPath(folder)}");
    return 0;
}

var path = args[0];
string? outDir = null, sheet = null;
var maxRows = new LoadOptions().MaxRows;
for (var i = 1; i < args.Length - 1; i++)
{
    switch (args[i])
    {
        case "--out": outDir = args[++i]; break;
        case "--sheet": sheet = args[++i]; break;
        case "--max-rows": maxRows = int.Parse(args[++i]); break;
    }
}

try
{
    var table = FileLoader.Load(path, new LoadOptions { MaxRows = maxRows, SheetName = sheet });
    var profile = DatasetProfiler.Profile(table, progress: new Progress<string>(s => Console.Error.WriteLine(s)));
    Console.WriteLine($"{profile.Source}: {profile.TotalRows:N0} rows, {profile.ColumnCount} columns, quality {profile.Quality.Overall:0}/100 ({profile.Quality.Grade}), {profile.Elapsed.TotalSeconds:0.0}s");
    Console.WriteLine();
    Console.WriteLine(profile.ExecutiveSummary);
    Console.WriteLine();
    foreach (var c in profile.Columns)
        Console.WriteLine($"  {c.Name,-28} {c.TypeLabel,-14} missing {c.MissingShare,6:P1}  distinct {c.Distinct,7:N0}  invalid {c.Invalid,5}");
    Console.WriteLine();
    foreach (var ins in profile.Insights)
        Console.WriteLine($"[{ins.SeverityLabel}] {ins.Title}\n    {ins.Detail}\n    -> {ins.Recommendation}");

    if (outDir is not null)
    {
        Directory.CreateDirectory(outDir);
        var stem = Path.GetFileNameWithoutExtension(path);
        var html = Path.Combine(outDir, $"{stem}-profile.html");
        var xlsx = Path.Combine(outDir, $"{stem}-profile.xlsx");
        var json = Path.Combine(outDir, $"{stem}-profile.json");
        HtmlReportExporter.Write(profile, html);
        ExcelReportExporter.Write(profile, xlsx);
        JsonReportExporter.Write(profile, json);
        Console.WriteLine($"\nWrote {html}\n      {xlsx}\n      {json}");
    }
    return 0;
}
catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
