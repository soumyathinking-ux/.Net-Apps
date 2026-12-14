using System.Globalization;
using System.Text.Json;

namespace DataProfiler.Core.Import;

/// <summary>
/// Reads JSON: an array of records, an object that wraps one (e.g. {"data": [...]}), or
/// newline-delimited JSON. Nested objects are flattened to "parent.child" columns.
/// </summary>
public static class JsonFileReader
{
    private const int MaxDepth = 4;

    public static LoadedTable Read(string path, LoadOptions? options = null)
    {
        using var stream = File.OpenRead(path);
        return Read(stream, Path.GetFileName(path), options);
    }

    public static LoadedTable Read(Stream stream, string sourceName, LoadOptions? options = null)
    {
        options ??= new LoadOptions();
        var notes = new List<string>();
        var records = new List<Dictionary<string, object?>>();
        var columns = new List<string>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        var sampler = new RowSampler(options.MaxRows, options.Seed);

        using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();

        void AddRecord(JsonElement element)
        {
            var flat = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (element.ValueKind == JsonValueKind.Object) Flatten(element, "", flat, 0);
            else flat["value"] = Scalar(element);
            foreach (var key in flat.Keys)
                if (known.Add(key)) columns.Add(key);
            records.Add(flat);
        }

        JsonDocument? doc = null;
        try
        {
            doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            // Not a single document: try one JSON object per line.
        }

        if (doc is not null)
        {
            using (doc)
            {
                var (array, path) = FindRecordArray(doc.RootElement, "");
                if (array is null) throw new InvalidDataException("No list of records was found in the JSON file.");
                if (path.Length > 0) notes.Add($"Records were read from the \"{path}\" list inside the file.");
                foreach (var item in array.Value.EnumerateArray()) AddRecord(item);
            }
        }
        else
        {
            var lineNo = 0;
            var bad = 0;
            foreach (var line in text.Split('\n'))
            {
                lineNo++;
                if (line.Trim().Length == 0) continue;
                try
                {
                    using var lineDoc = JsonDocument.Parse(line);
                    AddRecord(lineDoc.RootElement);
                }
                catch (JsonException)
                {
                    bad++;
                }
            }
            if (records.Count == 0) throw new InvalidDataException("The file isn't valid JSON.");
            notes.Add("Read as newline-delimited JSON (one record per line).");
            if (bad > 0) notes.Add($"{CsvFileReader.Plural(bad, "line")} couldn't be read as JSON and were skipped.");
        }

        var nested = columns.Count(c => c.Contains('.'));
        if (nested > 0) notes.Add($"Nested fields were flattened into {CsvFileReader.Plural(nested, "column")} such as \"{columns.First(c => c.Contains('.'))}\".");

        foreach (var r in records)
        {
            var row = new object?[columns.Count];
            for (var i = 0; i < columns.Count; i++) row[i] = r.TryGetValue(columns[i], out var v) ? v : null;
            sampler.Add(row);
        }
        var rows = sampler.Result();
        if (sampler.Seen > rows.Count) notes.Add($"The file has {sampler.Seen:N0} records, so a random sample of {rows.Count:N0} was analysed.");
        return new LoadedTable(sourceName, "JSON", HeaderDetector.MakeUnique(columns), rows, sampler.Seen, notes);
    }

    /// <summary>The largest array of objects in the document, searched breadth-first.</summary>
    private static (JsonElement? Array, string Path) FindRecordArray(JsonElement root, string path)
    {
        if (root.ValueKind == JsonValueKind.Array) return (root, path);
        if (root.ValueKind != JsonValueKind.Object) return (null, path);

        JsonElement? best = null;
        var bestPath = "";
        var bestCount = -1;
        var queue = new Queue<(JsonElement El, string Path, int Depth)>();
        queue.Enqueue((root, path, 0));
        while (queue.Count > 0)
        {
            var (el, p, depth) = queue.Dequeue();
            foreach (var prop in el.EnumerateObject())
            {
                var childPath = p.Length == 0 ? prop.Name : $"{p}.{prop.Name}";
                if (prop.Value.ValueKind == JsonValueKind.Array)
                {
                    var count = prop.Value.GetArrayLength();
                    var objects = prop.Value.EnumerateArray().Take(5).Count(x => x.ValueKind == JsonValueKind.Object);
                    if (objects > 0 && count > bestCount)
                    {
                        best = prop.Value;
                        bestPath = childPath;
                        bestCount = count;
                    }
                }
                else if (prop.Value.ValueKind == JsonValueKind.Object && depth < MaxDepth)
                {
                    queue.Enqueue((prop.Value, childPath, depth + 1));
                }
            }
        }
        // A single object with no list inside is one record.
        return best is null ? (root, path) : (best, bestPath);
    }

    private static void Flatten(JsonElement element, string prefix, Dictionary<string, object?> into, int depth)
    {
        foreach (var prop in element.EnumerateObject())
        {
            var key = prefix.Length == 0 ? prop.Name : $"{prefix}.{prop.Name}";
            var v = prop.Value;
            switch (v.ValueKind)
            {
                case JsonValueKind.Object when depth < MaxDepth:
                    Flatten(v, key, into, depth + 1);
                    break;
                case JsonValueKind.Object:
                    into[key] = v.GetRawText();
                    break;
                case JsonValueKind.Array:
                    var items = v.EnumerateArray().ToList();
                    into[key] = items.All(i => i.ValueKind is not JsonValueKind.Object and not JsonValueKind.Array)
                        ? string.Join("; ", items.Select(i => Scalar(i)?.ToString()))
                        : $"[{items.Count} items]";
                    break;
                default:
                    into[key] = Scalar(v);
                    break;
            }
        }
    }

    private static object? Scalar(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => string.IsNullOrWhiteSpace(v.GetString()) ? null : v.GetString(),
        JsonValueKind.Number => v.TryGetDouble(out var d) ? d : double.Parse(v.GetRawText(), CultureInfo.InvariantCulture),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => v.GetRawText(),
    };
}
