namespace ItilReportBuilder.Core.Import;

/// <summary>Opens a supported export by its extension.</summary>
public static class TableReader
{
    public static readonly string[] SupportedExtensions = [".csv", ".tsv", ".txt", ".xlsx", ".xlsm"];

    public static bool IsExcel(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".xlsx" or ".xlsm";

    public static RawTable Read(string path, string? sheetName = null)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("File not found.", path);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" or ".xlsm" => ExcelTableReader.Read(path, sheetName),
            ".csv" or ".tsv" or ".txt" => CsvTableReader.Read(path),
            ".xls" => throw new NotSupportedException("Old .xls files aren't supported. Save the file as .xlsx or CSV and try again."),
            _ => throw new NotSupportedException($"'{ext}' files aren't supported. Use CSV or .xlsx."),
        };
    }
}
