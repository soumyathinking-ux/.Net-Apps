namespace DataProfiler.Core.Import;

/// <summary>
/// A file as rows and columns, ready to profile. Cells keep the type the source gave
/// them: strings from CSV/XML; double, DateTime, bool or string from Excel, JSON and Parquet.
/// </summary>
public sealed class LoadedTable
{
    public LoadedTable(string sourceName, string format, IReadOnlyList<string> headers, IReadOnlyList<object?[]> rows,
        long totalRowCount, IReadOnlyList<string> loadNotes)
    {
        SourceName = sourceName;
        Format = format;
        Headers = headers;
        Rows = rows;
        TotalRowCount = totalRowCount;
        LoadNotes = loadNotes;
    }

    /// <summary>File name, plus the sheet for workbooks.</summary>
    public string SourceName { get; }

    /// <summary>CSV, Excel, JSON, XML or Parquet.</summary>
    public string Format { get; }

    public IReadOnlyList<string> Headers { get; }

    /// <summary>The rows that were analysed. Fewer than <see cref="TotalRowCount"/> when the file was sampled.</summary>
    public IReadOnlyList<object?[]> Rows { get; }

    /// <summary>Every data row in the file, including the ones a sample left out.</summary>
    public long TotalRowCount { get; }

    public bool IsSampled => TotalRowCount > Rows.Count;

    /// <summary>Plain-English notes on how the file was read, e.g. "Skipped 2 title rows above the header".</summary>
    public IReadOnlyList<string> LoadNotes { get; }

    public int ColumnCount => Headers.Count;

    public object? Cell(int row, int column) =>
        column >= 0 && column < Rows[row].Length ? Rows[row][column] : null;
}

/// <summary>Options that control how files are read.</summary>
public sealed record LoadOptions
{
    /// <summary>Rows kept for analysis. Bigger files are sampled at random, evenly across the file.</summary>
    public int MaxRows { get; init; } = 250_000;

    /// <summary>Workbook sheet to read. Null picks the sheet with the most data.</summary>
    public string? SheetName { get; init; }

    /// <summary>Seed for the random sample, so the same file always gives the same profile.</summary>
    public int Seed { get; init; } = 20261214;
}
