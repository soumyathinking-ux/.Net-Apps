using System.Globalization;
using System.Text.RegularExpressions;

namespace DataProfiler.Core.Values;

/// <summary>What a number looked like in the file, beyond its value.</summary>
[Flags]
public enum NumberHints
{
    None = 0,
    Currency = 1,
    Percent = 2,
    ThousandsSeparator = 4,
    IndianGrouping = 8,
    Accounting = 16,
    DecimalComma = 32,
}

/// <summary>
/// Reads the messy values exports contain: currency symbols (₹ $ £ €), Indian and
/// Western digit grouping, percentages, accounting negatives like (1,200), placeholders
/// such as "N/A" or "-" that really mean blank, and yes/no style booleans.
/// </summary>
public static partial class ValueParser
{
    private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "na", "n/a", "n.a.", "null", "nil", "none", "-", "--", "---", "?", "nan", "#n/a", "#na", "missing", "not available", "tbd", "tbc", "(blank)", "blank", "undefined", ".",
    };

    private static readonly HashSet<string> TrueWords = new(StringComparer.OrdinalIgnoreCase) { "true", "yes", "y", "t", "on", "active", "enabled" };
    private static readonly HashSet<string> FalseWords = new(StringComparer.OrdinalIgnoreCase) { "false", "no", "n", "f", "off", "inactive", "disabled" };

    private static readonly string[] CurrencyTokens = ["₹", "$", "£", "€", "¥", "Rs.", "Rs", "INR", "USD", "GBP", "EUR", "US$", "A$", "C$"];

    [GeneratedRegex(@"^\d{1,2}(,\d{2})+,\d{3}(\.\d+)?$")]
    private static partial Regex IndianGrouped();

    [GeneratedRegex(@"^\d{1,3}(,\d{3})+(\.\d+)?$")]
    private static partial Regex WesternGrouped();

    [GeneratedRegex(@"^\d{1,3}(\.\d{3})+,\d+$")]
    private static partial Regex EuropeanGrouped();

    [GeneratedRegex(@"^\d+,\d{1,2}$")]
    private static partial Regex DecimalCommaOnly();

    /// <summary>Null, empty or whitespace.</summary>
    public static bool IsBlank(object? value) =>
        value is null || (value is string s && string.IsNullOrWhiteSpace(s));

    /// <summary>Text that stands in for a missing value, such as "N/A", "null" or "-".</summary>
    public static bool IsPlaceholder(object? value) =>
        value is string s && Placeholders.Contains(s.Trim());

    /// <summary>Blank or a placeholder.</summary>
    public static bool IsMissing(object? value) => IsBlank(value) || IsPlaceholder(value);

    public static bool TryParseNumber(object? value, out double result) => TryParseNumber(value, out result, out _, out _);

    public static bool TryParseNumber(object? value, out double result, out NumberHints hints) => TryParseNumber(value, out result, out hints, out _);

    /// <summary>Parses a number written the way people write numbers in spreadsheets.</summary>
    public static bool TryParseNumber(object? value, out double result, out NumberHints hints, out string? currency)
    {
        result = 0;
        hints = NumberHints.None;
        currency = null;
        switch (value)
        {
            case null: return false;
            case double d: result = d; return !double.IsNaN(d) && !double.IsInfinity(d);
            case float f: result = f; return !float.IsNaN(f);
            case int i: result = i; return true;
            case long l: result = l; return true;
            case decimal m: result = (double)m; return true;
            case bool or DateTime: return false;
        }

        var s = value.ToString()!.Trim();
        if (s.Length == 0 || s.Length > 40) return false;

        var negative = false;
        if (s.StartsWith('(') && s.EndsWith(')'))
        {
            negative = true;
            hints |= NumberHints.Accounting;
            s = s[1..^1].Trim();
        }
        if (s.StartsWith('-') || s.StartsWith('−'))
        {
            negative = !negative;
            s = s[1..].Trim();
        }
        else if (s.StartsWith('+'))
        {
            s = s[1..].Trim();
        }

        foreach (var token in CurrencyTokens)
        {
            if (s.StartsWith(token, StringComparison.OrdinalIgnoreCase))
            {
                currency = NormaliseCurrency(token);
                s = s[token.Length..].Trim();
                break;
            }
            if (s.EndsWith(token, StringComparison.OrdinalIgnoreCase) && s.Length > token.Length)
            {
                currency = NormaliseCurrency(token);
                s = s[..^token.Length].Trim();
                break;
            }
        }
        if (currency is not null) hints |= NumberHints.Currency;

        // A minus after the symbol: "₹-500".
        if (s.StartsWith('-'))
        {
            negative = !negative;
            s = s[1..].Trim();
        }

        if (s.EndsWith('%'))
        {
            hints |= NumberHints.Percent;
            s = s[..^1].Trim();
        }

        if (s.Length == 0 || !(char.IsDigit(s[0]) || s[0] == '.')) return false;
        s = s.Replace(" ", "").Replace(" ", "").Replace("'", "");

        if (s.Contains(','))
        {
            if (IndianGrouped().IsMatch(s))
            {
                hints |= NumberHints.ThousandsSeparator | NumberHints.IndianGrouping;
                s = s.Replace(",", "");
            }
            else if (WesternGrouped().IsMatch(s))
            {
                hints |= NumberHints.ThousandsSeparator;
                s = s.Replace(",", "");
            }
            else if (EuropeanGrouped().IsMatch(s))
            {
                hints |= NumberHints.DecimalComma | NumberHints.ThousandsSeparator;
                s = s.Replace(".", "").Replace(',', '.');
            }
            else if (DecimalCommaOnly().IsMatch(s))
            {
                hints |= NumberHints.DecimalComma;
                s = s.Replace(',', '.');
            }
            else
            {
                return false;
            }
        }

        if (!double.TryParse(s, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out result))
            return false;
        if (double.IsInfinity(result)) return false;
        if (negative) result = -result;
        return true;
    }

    private static string NormaliseCurrency(string token) => token.ToUpperInvariant() switch
    {
        "RS." or "RS" or "INR" => "₹",
        "USD" or "US$" => "$",
        "GBP" => "£",
        "EUR" => "€",
        _ => token,
    };

    public static bool TryParseBool(object? value, out bool result)
    {
        result = false;
        switch (value)
        {
            case bool b: result = b; return true;
            case null: return false;
        }
        var s = value.ToString()!.Trim();
        if (TrueWords.Contains(s)) { result = true; return true; }
        if (FalseWords.Contains(s)) { result = false; return true; }
        return false;
    }

    /// <summary>The value as display text, trimmed.</summary>
    public static string Text(object? value) => value switch
    {
        null => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        double d => d.ToString("0.############", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        _ => value.ToString()!.Trim(),
    };
}
