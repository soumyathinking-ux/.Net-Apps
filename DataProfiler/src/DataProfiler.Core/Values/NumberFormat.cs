using System.Globalization;

namespace DataProfiler.Core.Values;

/// <summary>
/// Formats numbers the way a reader expects: rupee amounts with Indian grouping and
/// lakh/crore, other amounts with K/M/B, percentages with a % sign.
/// </summary>
public static class NumberFormat
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly CultureInfo India = CreateIndia();

    private static CultureInfo CreateIndia()
    {
        var c = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        c.NumberFormat.NumberGroupSizes = [3, 2];
        c.NumberFormat.CurrencyGroupSizes = [3, 2];
        return c;
    }

    /// <summary>A full-precision number with grouping, e.g. 12,34,567 for rupees or 1,234,567 otherwise.</summary>
    public static string Full(double value, string? currency = null, bool percent = false, int decimals = -1)
    {
        if (double.IsNaN(value)) return "–";
        if (percent) return value.ToString(decimals < 0 ? "0.##" : "F" + decimals, Inv) + "%";
        var abs = Math.Abs(value);
        var d = decimals >= 0 ? decimals : abs >= 1000 ? 0 : abs >= 1 ? 2 : 4;
        var culture = currency == "₹" ? India : Inv;
        var text = Math.Round(abs, d).ToString("N" + d, culture);
        if (d > 0 && text.Contains('.')) text = text.TrimEnd('0').TrimEnd('.');
        return (value < 0 ? "-" : "") + (currency ?? "") + text;
    }

    /// <summary>A short number for headlines, e.g. ₹12.4L, ₹3.1Cr, $4.2M, 18.5K.</summary>
    public static string Short(double value, string? currency = null, bool percent = false)
    {
        if (double.IsNaN(value)) return "–";
        if (percent) return value.ToString(Math.Abs(value) >= 10 ? "0" : "0.#", Inv) + "%";
        var abs = Math.Abs(value);
        var sign = value < 0 ? "-" : "";
        var c = currency ?? "";
        string body;
        if (currency == "₹")
        {
            body = abs switch
            {
                >= 1e7 => (abs / 1e7).ToString("0.##", Inv) + "Cr",
                >= 1e5 => (abs / 1e5).ToString("0.##", Inv) + "L",
                >= 1e3 => (abs / 1e3).ToString("0.#", Inv) + "K",
                _ => abs.ToString(abs >= 100 ? "0" : "0.##", Inv),
            };
        }
        else
        {
            body = abs switch
            {
                >= 1e9 => (abs / 1e9).ToString("0.##", Inv) + "B",
                >= 1e6 => (abs / 1e6).ToString("0.##", Inv) + "M",
                >= 1e4 => (abs / 1e3).ToString("0.#", Inv) + "K",
                _ => abs.ToString(abs >= 100 ? "N0" : "0.##", Inv),
            };
        }
        return sign + c + body;
    }

    /// <summary>A share as a percentage, e.g. 0.183 → "18.3%".</summary>
    public static string Pct(double share, int decimals = 1)
    {
        if (double.IsNaN(share)) return "–";
        var p = share * 100;
        if (p > 0 && p < 0.1) return "<0.1%";
        var t = p.ToString("F" + decimals, Inv);
        if (t.Contains('.')) t = t.TrimEnd('0').TrimEnd('.');
        return t + "%";
    }

    public static string Count(long n) => n.ToString("N0", Inv);

    public static string Month(DateTime d) => d.ToString("MMM yyyy", Inv);
}
