using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;

namespace ItilReportBuilder.Core.Import;

/// <summary>Reads CSV/TSV exports. Detects comma, semicolon, tab and pipe delimiters.</summary>
public static class CsvTableReader
{
    public static RawTable Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream, Path.GetFileName(path));
    }

    public static RawTable Read(Stream stream, string sourceName)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        var delimiter = DetectDelimiter(text);

        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = delimiter,
            HasHeaderRecord = true,
            BadDataFound = null,
            MissingFieldFound = null,
            DetectColumnCountChanges = false,
            TrimOptions = TrimOptions.Trim,
        };

        using var csv = new CsvReader(new StringReader(text), config);
        if (!csv.Read() || !csv.ReadHeader() || csv.HeaderRecord is null)
            throw new InvalidDataException("The file is empty or has no header row.");

        var headers = MakeUnique(csv.HeaderRecord.Select((h, i) => string.IsNullOrWhiteSpace(h) ? $"Column {i + 1}" : h.Trim()).ToArray());
        var rows = new List<object?[]>();
        while (csv.Read())
        {
            var cells = new object?[headers.Length];
            var any = false;
            for (var i = 0; i < headers.Length; i++)
            {
                var value = csv.TryGetField<string>(i, out var s) ? s : null;
                if (!string.IsNullOrWhiteSpace(value)) any = true;
                cells[i] = string.IsNullOrWhiteSpace(value) ? null : value;
            }
            if (any) rows.Add(cells);
        }
        return new RawTable(sourceName, headers, rows);
    }

    /// <summary>Picks the delimiter that splits the header line into the most columns.</summary>
    internal static string DetectDelimiter(string text)
    {
        var firstLine = text.Split('\n', 2)[0];
        string[] candidates = [",", ";", "\t", "|"];
        return candidates
            .Select(c => (c, count: CountOutsideQuotes(firstLine, c[0])))
            .OrderByDescending(x => x.count)
            .First().c;
    }

    private static int CountOutsideQuotes(string line, char delimiter)
    {
        var inQuotes = false;
        var count = 0;
        foreach (var ch in line)
        {
            if (ch == '"') inQuotes = !inQuotes;
            else if (ch == delimiter && !inQuotes) count++;
        }
        return count;
    }

    internal static string[] MakeUnique(string[] headers)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var result = new string[headers.Length];
        for (var i = 0; i < headers.Length; i++)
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
