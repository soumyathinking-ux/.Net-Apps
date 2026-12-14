namespace DataProfiler.Core.Import;

/// <summary>Opens any supported file by its extension.</summary>
public static class FileLoader
{
    public static readonly string[] SupportedExtensions =
        [".csv", ".tsv", ".txt", ".psv", ".xlsx", ".xlsm", ".json", ".jsonl", ".ndjson", ".xml", ".parquet"];

    public const string OpenFileFilter =
        "All supported files|*.csv;*.tsv;*.txt;*.psv;*.xlsx;*.xlsm;*.json;*.jsonl;*.ndjson;*.xml;*.parquet" +
        "|CSV and text (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt;*.psv" +
        "|Excel workbooks (*.xlsx;*.xlsm)|*.xlsx;*.xlsm" +
        "|JSON (*.json;*.jsonl)|*.json;*.jsonl;*.ndjson" +
        "|XML (*.xml)|*.xml" +
        "|Parquet (*.parquet)|*.parquet";

    public static bool IsSupported(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static bool IsWorkbook(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".xlsx" or ".xlsm";

    public static LoadedTable Load(string path, LoadOptions? options = null)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("File not found.", path);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" or ".xlsm" => ExcelFileReader.Read(path, options),
            ".json" or ".jsonl" or ".ndjson" => JsonFileReader.Read(path, options),
            ".xml" => XmlFileReader.Read(path, options),
            ".parquet" => ParquetFileReader.Read(path, options),
            ".csv" or ".tsv" or ".txt" or ".psv" => CsvFileReader.Read(path, options),
            ".xls" => throw new NotSupportedException("Old .xls workbooks aren't supported. Save the file as .xlsx or CSV and try again."),
            _ => throw new NotSupportedException($"'{ext}' files aren't supported yet. Try CSV, Excel, JSON, XML or Parquet."),
        };
    }
}
