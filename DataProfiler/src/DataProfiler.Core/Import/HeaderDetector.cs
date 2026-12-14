using DataProfiler.Core.Values;

namespace DataProfiler.Core.Import;

/// <summary>
/// Finds the header row in exports that put titles, dates or blank lines above the real
/// table, e.g. "Quarterly sales report" on row 1 and the column names on row 4.
/// </summary>
public static class HeaderDetector
{
    /// <summary>Rows looked at when searching for the header.</summary>
    public const int ScanRows = 30;

    /// <summary>Returns the index of the header row within <paramref name="rows"/>, or -1 when there is none.</summary>
    public static int FindHeaderRow(IReadOnlyList<object?[]> rows)
    {
        if (rows.Count == 0) return -1;
        var scan = Math.Min(rows.Count, ScanRows);
        var width = 0;
        for (var i = 0; i < scan; i++) width = Math.Max(width, NonEmpty(rows[i]));
        if (width == 0) return -1;

        var bestIndex = -1;
        var bestScore = double.MinValue;
        for (var i = 0; i < scan; i++)
        {
            var row = rows[i];
            var filled = NonEmpty(row);
            if (filled == 0) continue;
            // A header covers most of the table's width.
            if (filled < Math.Max(2, Math.Ceiling(width * 0.6)) && width > 1) continue;

            var texts = row.Where(c => !ValueParser.IsBlank(c)).ToList();
            var textShare = texts.Count(IsLabelLike) / (double)texts.Count;
            var unique = texts.Select(t => t!.ToString()!.Trim().ToLowerInvariant()).Distinct().Count() / (double)texts.Count;

            // The rows below a header look like data: at least some numbers or dates, similar width.
            var below = rows.Skip(i + 1).Take(10).Where(r => NonEmpty(r) > 0).ToList();
            var belowFit = below.Count == 0 ? 0.5 : below.Average(r => Math.Min(1.0, NonEmpty(r) / (double)filled));
            var belowDataShare = below.Count == 0 ? 0 : below.Average(r =>
            {
                var cells = r.Where(c => !ValueParser.IsBlank(c)).ToList();
                return cells.Count == 0 ? 0 : cells.Count(c => !IsLabelLike(c)) / (double)cells.Count;
            });

            var score = textShare * 3 + unique * 2 + belowFit + belowDataShare * 1.5 + filled / (double)width - i * 0.02;
            if (score > bestScore)
            {
                bestScore = score;
                bestIndex = i;
            }
            // The first row that clearly looks like a header wins; later rows only win on a clear margin.
            if (textShare >= 0.99 && unique >= 0.99 && filled >= width * 0.8) break;
        }
        return bestIndex;
    }

    /// <summary>Header-like text: not a number, not a date, not a boolean.</summary>
    private static bool IsLabelLike(object? cell)
    {
        if (cell is null) return false;
        if (cell is double or int or long or decimal or DateTime or bool) return false;
        var s = cell.ToString()!.Trim();
        if (s.Length == 0) return false;
        if (ValueParser.TryParseNumber(s, out _)) return false;
        if (DateValueParser.TryParse(s, DateOrder.DayFirst, out _)) return false;
        return true;
    }

    private static int NonEmpty(object?[] row) => row.Count(c => !ValueParser.IsBlank(c));

    /// <summary>Turns header cells into unique, non-empty column names.</summary>
    public static string[] MakeHeaders(object?[] headerRow, int width)
    {
        var names = new string[width];
        for (var i = 0; i < width; i++)
        {
            var raw = i < headerRow.Length ? headerRow[i] : null;
            var text = raw switch
            {
                null => "",
                DateTime d => d.ToString("yyyy-MM-dd"),
                _ => raw.ToString()!.Replace('\n', ' ').Replace('\r', ' ').Trim(),
            };
            names[i] = string.IsNullOrWhiteSpace(text) ? $"Column {i + 1}" : text;
        }
        return MakeUnique(names);
    }

    public static string[] MakeUnique(IReadOnlyList<string> headers)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var result = new string[headers.Count];
        for (var i = 0; i < headers.Count; i++)
        {
            var h = headers[i];
            if (seen.TryGetValue(h, out var n))
            {
                seen[h] = n + 1;
                result[i] = $"{h} ({n + 1})";
            }
            else
            {
                seen[h] = 1;
                result[i] = h;
            }
        }
        return result;
    }
}
