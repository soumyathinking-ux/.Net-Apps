using System.Globalization;
using System.Text.RegularExpressions;

namespace DataProfiler.Core.Values;

/// <summary>How to read numeric dates like 03/04/2026.</summary>
public enum DateOrder
{
    /// <summary>Decide from the data: any first part over 12 means day-first, and so on.</summary>
    Auto,
    /// <summary>03/04/2026 is 3 April (India, UK, most of the world).</summary>
    DayFirst,
    /// <summary>03/04/2026 is 4 March (US).</summary>
    MonthFirst,
}

/// <summary>
/// Parses dates in the forms exports use: ISO 8601, day-first and month-first numeric
/// dates, named months ("12 Jun 2026"), Excel serial numbers and real Excel dates.
/// </summary>
public static partial class DateValueParser
{
    private static readonly string[] IsoFormats =
    [
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy/MM/dd HH:mm:ss", "yyyy/MM/dd HH:mm", "yyyy/MM/dd",
        "yyyyMMdd",
    ];

    private static readonly string[] TimeSuffixes =
    [
        "", " HH:mm", " HH:mm:ss", " H:mm", " H:mm:ss", " h:mm tt", " h:mm:ss tt", " hh:mm tt", " hh:mm:ss tt",
    ];

    private static readonly string[] DayFirstDates = ["dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yy", "d/M/yy"];
    private static readonly string[] MonthFirstDates = ["MM/dd/yyyy", "M/d/yyyy", "MM-dd-yyyy", "M-d-yyyy", "MM.dd.yyyy", "M.d.yyyy", "MM/dd/yy", "M/d/yy"];
    private static readonly string[] NamedMonthDates =
    [
        "d MMM yyyy", "dd MMM yyyy", "d MMMM yyyy", "dd MMMM yyyy", "MMM d, yyyy", "MMMM d, yyyy", "MMM d yyyy", "d-MMM-yyyy", "dd-MMM-yyyy",
        "d-MMM-yy", "dd-MMM-yy", "ddd MMM d yyyy", "ddd, d MMM yyyy", "MMM yyyy", "MMMM yyyy", "MMM-yy", "MMM-yyyy",
    ];

    private static readonly string[] DayFirstFormats = Combine(DayFirstDates);
    private static readonly string[] MonthFirstFormats = Combine(MonthFirstDates);
    private static readonly string[] NamedFormats = Combine(NamedMonthDates);

    [GeneratedRegex(@"^\s*(\d{1,2})[/\-.](\d{1,2})[/\-.](\d{2,4})")]
    private static partial Regex NumericDatePrefix();

    private static string[] Combine(string[] dates) => dates.SelectMany(d => TimeSuffixes.Select(t => d + t)).ToArray();

    /// <summary>Parses one value. Returns false for blanks and values that aren't dates.</summary>
    public static bool TryParse(object? value, DateOrder order, out DateTime result)
    {
        result = default;
        switch (value)
        {
            case null: return false;
            case DateTime dt: result = dt; return true;
            case DateTimeOffset dto: result = dto.DateTime; return true;
            case double or int or long or bool: return false; // plain numbers are numbers, not dates
        }

        var s = value.ToString()?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length < 6 || s.Length > 40) return false;
        if (!s.Any(char.IsDigit)) return false;

        var inv = CultureInfo.InvariantCulture;
        if (s.Length == 8 && s.All(char.IsDigit))
        {
            // 20260314 only counts as a date in a plausible range.
            if (DateTime.TryParseExact(s, "yyyyMMdd", inv, DateTimeStyles.None, out result) && result.Year is >= 1950 and <= 2100) return true;
            return false;
        }
        if (DateTime.TryParseExact(s, IsoFormats, inv, DateTimeStyles.AllowWhiteSpaces, out result)) return true;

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
        return false;
    }

    /// <summary>
    /// Looks at numeric dates like 03/04/2026. A first part over 12 proves day-first; a
    /// second part over 12 proves month-first. With no proof, day-first is assumed and flagged.
    /// </summary>
    public static DateOrderDetection DetectOrder(IEnumerable<object?> values)
    {
        var dayFirst = 0;
        var monthFirst = 0;
        var numeric = 0;
        foreach (var v in values)
        {
            if (v is not string s) continue;
            var m = NumericDatePrefix().Match(s);
            if (!m.Success) continue;
            numeric++;
            var a = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var b = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (a > 12 && b <= 12) dayFirst++;
            else if (b > 12 && a <= 12) monthFirst++;
        }

        if (numeric == 0) return new DateOrderDetection(DateOrder.DayFirst, false, false, 0, 0);
        if (dayFirst > 0 && monthFirst == 0) return new(DateOrder.DayFirst, false, true, dayFirst, monthFirst);
        if (monthFirst > 0 && dayFirst == 0) return new(DateOrder.MonthFirst, false, true, dayFirst, monthFirst);
        if (dayFirst == 0 && monthFirst == 0) return new(DateOrder.DayFirst, true, true, 0, 0);
        return new(dayFirst >= monthFirst ? DateOrder.DayFirst : DateOrder.MonthFirst, true, true, dayFirst, monthFirst);
    }
}

/// <summary>The result of looking at a column's numeric dates.</summary>
/// <param name="Order">The order that was chosen.</param>
/// <param name="Ambiguous">True when the data can't prove the order, or proves both.</param>
/// <param name="HasNumericDates">True when the column has dates like 03/04/2026 at all.</param>
/// <param name="DayFirstEvidence">Values that only make sense day-first, such as 25/03/2026.</param>
/// <param name="MonthFirstEvidence">Values that only make sense month-first, such as 03/25/2026.</param>
public sealed record DateOrderDetection(DateOrder Order, bool Ambiguous, bool HasNumericDates, int DayFirstEvidence, int MonthFirstEvidence)
{
    public bool Mixed => DayFirstEvidence > 0 && MonthFirstEvidence > 0;
}
