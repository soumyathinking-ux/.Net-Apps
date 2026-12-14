namespace ItilReportBuilder.Core.Import;

/// <summary>
/// A file as rows and columns, before any mapping. Cells keep the type the
/// source gave them: strings from CSV; DateTime, double, bool or string from Excel.
/// </summary>
public sealed class RawTable
{
    public RawTable(string sourceName, IReadOnlyList<string> headers, IReadOnlyList<object?[]> rows)
    {
        SourceName = sourceName;
        Headers = headers;
        Rows = rows;
    }

    public string SourceName { get; }
    public IReadOnlyList<string> Headers { get; }
    public IReadOnlyList<object?[]> Rows { get; }
    public int RowCount => Rows.Count;

    public object? Cell(int row, int column) =>
        column >= 0 && column < Rows[row].Length ? Rows[row][column] : null;

    /// <summary>Up to <paramref name="max"/> non-empty values from a column, for previews and detection.</summary>
    public IEnumerable<object> Sample(int column, int max = 200)
    {
        var taken = 0;
        foreach (var row in Rows)
        {
            if (taken >= max) yield break;
            if (column >= row.Length) continue;
            var v = row[column];
            if (v is null || (v is string s && string.IsNullOrWhiteSpace(s))) continue;
            taken++;
            yield return v;
        }
    }
}
