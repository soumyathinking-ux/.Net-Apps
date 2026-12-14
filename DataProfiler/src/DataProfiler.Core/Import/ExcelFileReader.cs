using ClosedXML.Excel;

namespace DataProfiler.Core.Import;

/// <summary>
/// Reads .xlsx/.xlsm workbooks. Picks the sheet with the most data, finds the header row
/// under any title block, and fills merged cells so every row carries its value.
/// </summary>
public static class ExcelFileReader
{
    public static IReadOnlyList<string> SheetNames(string path)
    {
        using var wb = new XLWorkbook(path);
        return wb.Worksheets.Select(w => w.Name).ToList();
    }

    public static LoadedTable Read(string path, LoadOptions? options = null)
    {
        options ??= new LoadOptions();
        var notes = new List<string>();
        using var wb = new XLWorkbook(path);

        IXLWorksheet ws;
        if (options.SheetName is not null)
        {
            ws = wb.Worksheets.FirstOrDefault(w => string.Equals(w.Name, options.SheetName, StringComparison.OrdinalIgnoreCase))
                 ?? throw new InvalidDataException($"The workbook has no sheet called '{options.SheetName}'.");
        }
        else
        {
            ws = wb.Worksheets
                .Select(w => (w, cells: w.RangeUsed() is { } r ? (long)r.RowCount() * r.ColumnCount() : 0))
                .OrderByDescending(x => x.cells).First().w;
            if (wb.Worksheets.Count > 1)
                notes.Add($"The workbook has {wb.Worksheets.Count} sheets; '{ws.Name}' has the most data, so it was analysed.");
        }

        var used = ws.RangeUsed() ?? throw new InvalidDataException($"Sheet '{ws.Name}' is empty.");
        var firstRow = used.FirstRow().RowNumber();
        var lastRow = used.LastRow().RowNumber();
        var firstCol = used.FirstColumn().ColumnNumber();
        var lastCol = used.LastColumn().ColumnNumber();
        var width = lastCol - firstCol + 1;

        // Merged cells: the value lives in the top-left cell only. Copy it across the area.
        var merged = new Dictionary<(int Row, int Col), object?>();
        var mergedAreas = 0;
        foreach (var range in ws.MergedRanges)
        {
            var value = ToClr(range.FirstCell());
            if (value is null) continue;
            mergedAreas++;
            foreach (var cell in range.Cells())
                merged[(cell.Address.RowNumber, cell.Address.ColumnNumber)] = value;
        }

        object?[] ReadRow(int r)
        {
            var row = new object?[width];
            for (var c = 0; c < width; c++)
            {
                var col = firstCol + c;
                row[c] = merged.TryGetValue((r, col), out var v) ? v : ToClr(ws.Cell(r, col));
            }
            return row;
        }

        var leading = new List<object?[]>();
        for (var r = firstRow; r <= Math.Min(lastRow, firstRow + HeaderDetector.ScanRows - 1); r++) leading.Add(ReadRow(r).Select(c => c is ExcelError ? null : c).ToArray());
        var headerOffset = HeaderDetector.FindHeaderRow(leading);
        if (headerOffset < 0) throw new InvalidDataException($"No header row was found on sheet '{ws.Name}'.");
        if (headerOffset > 0) notes.Add($"Skipped {CsvFileReader.Plural(headerOffset, "row")} above the header (titles or notes).");
        if (mergedAreas > 0) notes.Add($"Filled {CsvFileReader.Plural(mergedAreas, "merged cell area")} so each row carries its own value.");

        var headers = HeaderDetector.MakeHeaders(leading[headerOffset], width);
        var sampler = new RowSampler(options.MaxRows, options.Seed);
        var formulaErrors = 0;
        for (var r = firstRow + headerOffset + 1; r <= lastRow; r++)
        {
            var row = ReadRow(r);
            for (var c = 0; c < width; c++)
                if (row[c] is ExcelError) { formulaErrors++; row[c] = null; }
            if (row.All(c => c is null)) continue;
            sampler.Add(row);
        }
        if (formulaErrors > 0) notes.Add(formulaErrors == 1 ? "1 cell held a formula error (#N/A, #DIV/0! or similar) and was treated as blank." : $"{formulaErrors:N0} cells held formula errors such as #N/A or #DIV/0! and were treated as blank.");

        var rows = sampler.Result();
        if (sampler.Seen > rows.Count)
            notes.Add($"The sheet has {sampler.Seen:N0} rows, so a random sample of {rows.Count:N0} was analysed.");
        return new LoadedTable($"{Path.GetFileName(path)} [{ws.Name}]", "Excel", headers, rows, sampler.Seen, notes);
    }

    private sealed class ExcelError
    {
        public static readonly ExcelError Instance = new();
    }

    private static object? ToClr(IXLCell cell)
    {
        if (cell.IsEmpty()) return null;
        var v = cell.Value;
        return v.Type switch
        {
            XLDataType.DateTime => v.GetDateTime(),
            XLDataType.Number => v.GetNumber(),
            XLDataType.Boolean => v.GetBoolean(),
            XLDataType.TimeSpan => v.GetTimeSpan().ToString(),
            XLDataType.Text => string.IsNullOrWhiteSpace(v.GetText()) ? null : v.GetText(),
            XLDataType.Error => ExcelError.Instance,
            _ => cell.GetFormattedString(),
        };
    }
}
