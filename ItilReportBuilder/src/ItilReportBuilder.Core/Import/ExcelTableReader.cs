using ClosedXML.Excel;

namespace ItilReportBuilder.Core.Import;

/// <summary>Reads .xlsx/.xlsm exports. The header is the first non-empty row of the chosen sheet.</summary>
public static class ExcelTableReader
{
    public static IReadOnlyList<string> SheetNames(string path)
    {
        using var wb = new XLWorkbook(path);
        return wb.Worksheets.Select(w => w.Name).ToList();
    }

    public static RawTable Read(string path, string? sheetName = null)
    {
        using var wb = new XLWorkbook(path);
        var ws = sheetName is null
            ? wb.Worksheets.FirstOrDefault(w => w.RangeUsed() is not null) ?? wb.Worksheet(1)
            : wb.Worksheet(sheetName);

        var used = ws.RangeUsed() ?? throw new InvalidDataException($"Sheet '{ws.Name}' is empty.");
        var firstRow = used.FirstRow().RowNumber();
        var lastRow = used.LastRow().RowNumber();
        var firstCol = used.FirstColumn().ColumnNumber();
        var lastCol = used.LastColumn().ColumnNumber();

        var headerCells = Enumerable.Range(firstCol, lastCol - firstCol + 1)
            .Select((c, i) =>
            {
                var text = ws.Cell(firstRow, c).GetFormattedString().Trim();
                return string.IsNullOrEmpty(text) ? $"Column {i + 1}" : text;
            })
            .ToArray();
        var headers = CsvTableReader.MakeUnique(headerCells);

        var rows = new List<object?[]>();
        for (var r = firstRow + 1; r <= lastRow; r++)
        {
            var cells = new object?[headers.Length];
            var any = false;
            for (var i = 0; i < headers.Length; i++)
            {
                var cell = ws.Cell(r, firstCol + i);
                var value = ToClr(cell);
                if (value is not null) any = true;
                cells[i] = value;
            }
            if (any) rows.Add(cells);
        }
        return new RawTable($"{Path.GetFileName(path)} [{ws.Name}]", headers, rows);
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
            XLDataType.Text => string.IsNullOrWhiteSpace(v.GetText()) ? null : v.GetText().Trim(),
            XLDataType.Error => null,
            _ => cell.GetFormattedString(),
        };
    }
}
