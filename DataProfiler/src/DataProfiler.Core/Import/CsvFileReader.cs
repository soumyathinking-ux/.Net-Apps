using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;

namespace DataProfiler.Core.Import;

/// <summary>
/// Reads delimited text (CSV, TSV, pipe or semicolon separated). Detects the encoding,
/// the delimiter and the header row, and streams the file so very large files are
/// sampled instead of loaded whole.
/// </summary>
public static class CsvFileReader
{
    public static LoadedTable Read(string path, LoadOptions? options = null)
    {
        using var stream = File.OpenRead(path);
        return Read(stream, Path.GetFileName(path), options);
    }

    public static LoadedTable Read(Stream stream, string sourceName, LoadOptions? options = null)
    {
        options ??= new LoadOptions();
        var notes = new List<string>();
        var seekable = stream.CanSeek ? stream : CopyToMemory(stream);

        var (encoding, encodingName) = TextEncodingDetector.Detect(seekable);
        notes.Add($"Read as {encodingName} text.");

        string head;
        using (var probe = new StreamReader(seekable, encoding, detectEncodingFromByteOrderMarks: true, bufferSize: 65536, leaveOpen: true))
        {
            var chars = new char[64 * 1024];
            var got = probe.ReadBlock(chars, 0, chars.Length);
            head = new string(chars, 0, got);
        }
        seekable.Position = 0;

        var delimiter = DetectDelimiter(head);
        notes.Add($"Columns are separated by {DelimiterName(delimiter)}.");

        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = delimiter,
            HasHeaderRecord = false,
            BadDataFound = null,
            MissingFieldFound = null,
            DetectColumnCountChanges = false,
            IgnoreBlankLines = true,
            TrimOptions = TrimOptions.None,
        };

        using var reader = new StreamReader(seekable, encoding, detectEncodingFromByteOrderMarks: true, bufferSize: 65536, leaveOpen: true);
        using var csv = new CsvReader(reader, config);

        var leading = new List<object?[]>();
        while (leading.Count < HeaderDetector.ScanRows && csv.Read())
            leading.Add(ToRow(csv.Parser.Record));
        if (leading.Count == 0) throw new InvalidDataException("The file is empty.");

        var headerIndex = HeaderDetector.FindHeaderRow(leading);
        if (headerIndex < 0) throw new InvalidDataException("No header row was found in the first 30 lines.");
        if (headerIndex > 0) notes.Add($"Skipped {Plural(headerIndex, "line")} above the header (titles or notes).");

        var width = leading.Max(r => r.Length);
        var headers = HeaderDetector.MakeHeaders(leading[headerIndex], width);

        var sampler = new RowSampler(options.MaxRows, options.Seed);
        var ragged = 0L;
        void Take(object?[] record)
        {
            if (record.All(c => c is null)) return;
            if (record.Length != width) ragged++;
            var row = new object?[width];
            Array.Copy(record, row, Math.Min(width, record.Length));
            sampler.Add(row);
        }

        foreach (var record in leading.Skip(headerIndex + 1)) Take(record);
        while (csv.Read()) Take(ToRow(csv.Parser.Record));

        if (ragged > 0) notes.Add($"{Plural(ragged, "row")} had a different number of fields from the header; extra fields were dropped and missing ones left blank.");
        var rows = sampler.Result();
        if (sampler.Seen > rows.Count)
            notes.Add($"The file has {sampler.Seen:N0} rows, so a random sample of {rows.Count:N0} was analysed. Counts are scaled where noted.");

        return new LoadedTable(sourceName, "CSV", headers, rows, sampler.Seen, notes);
    }

    private static object?[] ToRow(string[]? record)
    {
        if (record is null) return [];
        var row = new object?[record.Length];
        for (var i = 0; i < record.Length; i++)
            row[i] = string.IsNullOrWhiteSpace(record[i]) ? null : record[i];
        return row;
    }

    /// <summary>
    /// Picks the delimiter that splits the first lines into the same number of fields most
    /// consistently, preferring more fields.
    /// </summary>
    public static string DetectDelimiter(string text)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).Take(40).ToList();
        if (lines.Count == 0) return ",";
        string[] candidates = [",", ";", "\t", "|"];
        var best = ",";
        var bestScore = -1.0;
        foreach (var c in candidates)
        {
            var counts = lines.Select(l => CountOutsideQuotes(l, c[0])).ToList();
            var mode = counts.GroupBy(x => x).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First();
            if (mode.Key == 0) continue;
            var consistency = mode.Count() / (double)counts.Count;
            var score = consistency * 10 + Math.Min(mode.Key, 50) * 0.1;
            if (score > bestScore)
            {
                bestScore = score;
                best = c;
            }
        }
        return best;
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

    private static string DelimiterName(string d) => d switch
    {
        "," => "commas",
        ";" => "semicolons",
        "\t" => "tabs",
        "|" => "pipes",
        _ => $"'{d}'",
    };

    private static MemoryStream CopyToMemory(Stream s)
    {
        var ms = new MemoryStream();
        s.CopyTo(ms);
        ms.Position = 0;
        return ms;
    }

    internal static string Plural(long n, string word) => n == 1 ? $"1 {word}" : $"{n:N0} {word}s";
}
