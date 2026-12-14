using System.Globalization;
using System.Text.RegularExpressions;

namespace ItilReportBuilder.Core.Parsing;

/// <summary>How to read dates like 03/04/2026.</summary>
public enum DateOrder
{
    Auto,
    DayFirst,
    MonthFirst,
}

/// <summary>
/// Parses the date formats incident tools export: ISO 8601, day-first and
/// month-first numeric dates, '12 Jun 2026 14:05', Excel serial numbers and
/// real Excel dates. Time zones are not converted: the wall-clock time in the
/// file is kept, so all columns should come from the same export.
/// </summary>
public static partial class DateParser
{
    private static readonly string[] IsoFormats =
    [
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy/MM/dd HH:mm:ss", "yyyy/MM/dd HH:mm", "yyyy/MM/dd",
    ];

    private static readonly string[] TimeSuffixes =
    [
        "", " HH:mm", " HH:mm:ss", " H:mm", " H:mm:ss", " h:mm tt", " h:mm:ss tt", " hh:mm tt", " hh:mm:ss tt",
    ];

    private static readonly string[] DayFirstDates = ["dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yy", "d/M/yy"];
    private static readonly string[] MonthFirstDates = ["MM/dd/yyyy", "M/d/yyyy", "MM-dd-yyyy", "M-d-yyyy", "MM.dd.yyyy", "M.d.yyyy", "MM/dd/yy", "M/d/yy"];
    private static readonly string[] NamedMonthDates = ["d MMM yyyy", "dd MMM yyyy", "d MMMM yyyy", "MMM d, yyyy", "MMMM d, yyyy", "d-MMM-yyyy", "dd-MMM-yyyy", "d-MMM-yy", "dd-MMM-yy", "ddd MMM d yyyy", "ddd, d MMM yyyy"];

    private static readonly string[] DayFirstFormats = Combine(DayFirstDates);
    private static readonly string[] MonthFirstFormats = Combine(MonthFirstDates);
    private static readonly string[] NamedFormats = Combine(NamedMonthDates);

    [GeneratedRegex(@"^\s*(\d{1,2})[/\-.](\d{1,2})[/\-.](\d{2,4})")]
    private static partial Regex NumericDatePrefix();

    private static string[] Combine(string[] dates) =>
        dates.SelectMany(d => TimeSuffixes.Select(t => d + t)).ToArray();

    /// <summary>Parses one value. Returns false for empty or unreadable values.</summary>
    public static bool TryParse(object? value, DateOrder order, out DateTime result)
    {
        result = default;
        switch (value)
        {
            case null:
                return false;
            case DateTime dt:
                result = dt;
                return true;
            case DateTimeOffset dto:
                result = dto.DateTime;
                return true;
            case double d:
                return TryFromOaDate(d, out result);
            case int i:
                return TryFromOaDate(i, out result);
        }

        var s = value.ToString()?.Trim();
        if (string.IsNullOrEmpty(s)) return false;

        var inv = CultureInfo.InvariantCulture;
        if (DateTime.TryParseExact(s, IsoFormats, inv, DateTimeStyles.AllowWhiteSpaces, out result)) return true;

        // ISO with an offset or Z: keep the wall-clock time as written.
        if (s.Length >= 10 && char.IsDigit(s[0]) && s[4] == '-' &&
            DateTimeOffset.TryParse(s, inv, DateTimeStyles.AllowWhiteSpaces, out var offset))
        {
            result = offset.DateTime;
            return true;
        }

        var effective = order == DateOrder.Auto ? DateOrder.DayFirst : order;
        var first = effective == DateOrder.DayFirst ? DayFirstFormats : MonthFirstFormats;
        if (DateTime.TryParseExact(s, first, inv, DateTimeStyles.AllowWhiteSpaces, out result)) return true;
        if (order == DateOrder.Auto && DateTime.TryParseExact(s, MonthFirstFormats, inv, DateTimeStyles.AllowWhiteSpaces, out result)) return true;
        if (DateTime.TryParseExact(s, NamedFormats, inv, DateTimeStyles.AllowWhiteSpaces, out result)) return true;

        // Excel serial number stored as text, e.g. "46174.5625".
        if (double.TryParse(s, NumberStyles.Float, inv, out var serial)) return TryFromOaDate(serial, out result);

        return false;
    }

    /// <summary>Accepts serial numbers between 1954 and 2119, so plain counts aren't read as dates.</summary>
    private static bool TryFromOaDate(double serial, out DateTime result)
    {
        result = default;
        if (serial < 20000 || serial > 80000) return false;
        result = DateTime.FromOADate(serial);
        return true;
    }

    /// <summary>
    /// Looks at numeric dates like 03/04/2026 across one or more columns. If any first
    /// part is over 12 the file is day-first; if any second part is over 12 it is month-first.
    /// </summary>
    public static DateOrderDetection DetectOrder(IEnumerable<object> values)
    {
        var dayFirstEvidence = 0;
        var monthFirstEvidence = 0;
        var numeric = 0;
        foreach (var v in values)
        {
            if (v is not string s) continue;
            var m = NumericDatePrefix().Match(s);
            if (!m.Success) continue;
            numeric++;
            var a = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var b = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (a > 12 && b <= 12) dayFirstEvidence++;
            else if (b > 12 && a <= 12) monthFirstEvidence++;
        }

        if (numeric == 0) return new DateOrderDetection(DateOrder.DayFirst, Ambiguous: false, HasNumericDates: false);
        if (dayFirstEvidence > 0 && monthFirstEvidence == 0) return new(DateOrder.DayFirst, false, true);
        if (monthFirstEvidence > 0 && dayFirstEvidence == 0) return new(DateOrder.MonthFirst, false, true);
        if (dayFirstEvidence == 0 && monthFirstEvidence == 0) return new(DateOrder.DayFirst, true, true);
        // Mixed evidence: go with the majority but flag it.
        return new(dayFirstEvidence >= monthFirstEvidence ? DateOrder.DayFirst : DateOrder.MonthFirst, true, true);
    }
}

public sealed record DateOrderDetection(DateOrder Order, bool Ambiguous, bool HasNumericDates);
