using System.Xml;
using System.Xml.Linq;

namespace DataProfiler.Core.Import;

/// <summary>
/// Reads XML by finding the element that repeats as a record (e.g. &lt;item&gt; under
/// &lt;items&gt;). Attributes become columns, and child elements become columns too,
/// nested ones as "parent.child".
/// </summary>
public static class XmlFileReader
{
    private const int MaxDepth = 3;

    public static LoadedTable Read(string path, LoadOptions? options = null)
    {
        using var stream = File.OpenRead(path);
        return Read(stream, Path.GetFileName(path), options);
    }

    public static LoadedTable Read(Stream stream, string sourceName, LoadOptions? options = null)
    {
        options ??= new LoadOptions();
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
        XDocument doc;
        using (var xr = XmlReader.Create(stream, settings)) doc = XDocument.Load(xr);
        if (doc.Root is null) throw new InvalidDataException("The XML file is empty.");

        var recordName = FindRecordElement(doc.Root)
                         ?? throw new InvalidDataException("No repeating record element was found in the XML file.");
        var records = doc.Root.DescendantsAndSelf().Where(e => e.Name == recordName).ToList();

        var columns = new List<string>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        var flatRecords = new List<Dictionary<string, string?>>();
        foreach (var rec in records)
        {
            var flat = new Dictionary<string, string?>(StringComparer.Ordinal);
            Flatten(rec, "", flat, 0);
            foreach (var k in flat.Keys)
                if (known.Add(k)) columns.Add(k);
            flatRecords.Add(flat);
        }

        var sampler = new RowSampler(options.MaxRows, options.Seed);
        foreach (var f in flatRecords)
        {
            var row = new object?[columns.Count];
            for (var i = 0; i < columns.Count; i++)
                row[i] = f.TryGetValue(columns[i], out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;
            sampler.Add(row);
        }

        var notes = new List<string> { $"Each <{recordName.LocalName}> element was read as one row." };
        var rows = sampler.Result();
        if (sampler.Seen > rows.Count) notes.Add($"The file has {sampler.Seen:N0} records, so a random sample of {rows.Count:N0} was analysed.");
        return new LoadedTable(sourceName, "XML", HeaderDetector.MakeUnique(columns), rows, sampler.Seen, notes);
    }

    /// <summary>The element name that repeats most under one parent and carries data.</summary>
    internal static XName? FindRecordElement(XElement root)
    {
        XName? best = null;
        var bestCount = 0;
        foreach (var parent in root.DescendantsAndSelf())
        {
            foreach (var group in parent.Elements().GroupBy(e => e.Name))
            {
                var count = group.Count();
                if (count < 2) continue;
                var hasData = group.Take(5).Any(e => e.HasAttributes || e.HasElements);
                if (!hasData) continue;
                if (count > bestCount)
                {
                    bestCount = count;
                    best = group.Key;
                }
            }
        }
        return best;
    }

    private static void Flatten(XElement element, string prefix, Dictionary<string, string?> into, int depth)
    {
        foreach (var attr in element.Attributes().Where(a => !a.IsNamespaceDeclaration))
            into[prefix.Length == 0 ? attr.Name.LocalName : $"{prefix}.{attr.Name.LocalName}"] = attr.Value;

        foreach (var child in element.Elements())
        {
            var key = prefix.Length == 0 ? child.Name.LocalName : $"{prefix}.{child.Name.LocalName}";
            if ((child.HasElements || child.HasAttributes) && depth < MaxDepth) Flatten(child, key, into, depth + 1);
            else if (into.TryGetValue(key, out var existing) && existing is not null) into[key] = existing + "; " + child.Value;
            else into[key] = child.HasElements ? string.Join(" ", child.Elements().Select(e => e.Value)) : child.Value;
        }

        if (!element.HasElements && !string.IsNullOrWhiteSpace(element.Value) && prefix.Length == 0 && element.HasAttributes)
            into["value"] = element.Value;
    }
}
