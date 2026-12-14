using Parquet;
using Parquet.Serialization;

namespace DataProfiler.Core.Import;

/// <summary>
/// Reads Apache Parquet files column by column. Large files are sampled with an even
/// stride across every row group so the whole file is represented.
/// </summary>
public static class ParquetFileReader
{
    public static LoadedTable Read(string path, LoadOptions? options = null)
    {
        using var stream = File.OpenRead(path);
        return ReadAsync(stream, Path.GetFileName(path), options).GetAwaiter().GetResult();
    }

    public static async Task<LoadedTable> ReadAsync(Stream stream, string sourceName, LoadOptions? options = null)
    {
        options ??= new LoadOptions();
        var notes = new List<string>();

        long total = 0;
        int groupCount;
        var groupRows = new List<long>();
        await using (var reader = await ParquetReader.CreateAsync(stream, leaveStreamOpen: true))
        {
            groupCount = reader.RowGroupCount;
            for (var g = 0; g < groupCount; g++)
            {
                using var rg = reader.OpenRowGroupReader(g);
                groupRows.Add(rg.RowCount);
                total += rg.RowCount;
            }
        }
        var keep = Math.Min(total, (long)options.MaxRows);
        long seen = 0;

        var headers = new List<string>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var flatRows = new List<Dictionary<string, object?>>();
        var parquetOptions = new ParquetOptions();
        for (var g = 0; g < groupCount; g++)
        {
            stream.Position = 0;
            var result = await ParquetSerializer.DeserializeUntypedAsync(stream, parquetOptions, g);
            for (var r = 0; r < result.Data.Count; r++, seen++)
            {
                // Keep exactly `keep` rows, spread evenly across the whole file.
                if (keep < total && (seen + 1) * keep / total == seen * keep / total) continue;
                var flat = new Dictionary<string, object?>(StringComparer.Ordinal);
                Flatten(result.Data[r], "", flat, 0);
                foreach (var key in flat.Keys)
                    if (!index.ContainsKey(key)) { index[key] = headers.Count; headers.Add(key); }
                flatRows.Add(flat);
            }
        }

        var rows = new List<object?[]>(flatRows.Count);
        foreach (var flat in flatRows)
        {
            var row = new object?[headers.Count];
            foreach (var (key, value) in flat) row[index[key]] = value;
            rows.Add(row);
        }

        notes.Add($"Read {CsvFileReader.Plural(groupCount, "row group")} with {CsvFileReader.Plural(headers.Count, "typed column")}.");
        if (keep < total) notes.Add($"The file has {total:N0} rows, so {rows.Count:N0} rows spread evenly across it were analysed.");
        return new LoadedTable(sourceName, "Parquet", HeaderDetector.MakeUnique(headers), rows, total, notes);
    }

    private static void Flatten(IDictionary<string, object> source, string prefix, Dictionary<string, object?> target, int depth)
    {
        foreach (var (key, value) in source)
        {
            var name = prefix.Length == 0 ? key : prefix + "." + key;
            switch (value)
            {
                case IDictionary<string, object> nested when depth < 4:
                    Flatten(nested, name, target, depth + 1);
                    break;
                case System.Collections.IList list and not byte[]:
                    target[name] = list.Count == 0 ? null
                        : list.Cast<object?>().All(v => v is null or string or ValueType)
                            ? string.Join("; ", list.Cast<object?>().Select(v => Convert(v)?.ToString()))
                            : $"[{list.Count} items]";
                    break;
                default:
                    target[name] = Convert(value);
                    break;
            }
        }
    }

    private static object? Convert(object? v) => v switch
    {
        null => null,
        string s => string.IsNullOrWhiteSpace(s) ? null : s,
        DateTime d => d,
        DateTimeOffset o => o.DateTime,
        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
        TimeSpan t => t.ToString(),
        TimeOnly t => t.ToString("HH:mm:ss"),
        bool b => b,
        decimal m => (double)m,
        double d => d,
        float f => (double)f,
        long l => (double)l,
        int i => (double)i,
        short s => (double)s,
        byte b => (double)b,
        sbyte b => (double)b,
        uint u => (double)u,
        ulong u => (double)u,
        ushort u => (double)u,
        byte[] bytes => $"[{bytes.Length} bytes]",
        _ => v.ToString(),
    };
}
