using System.Globalization;

namespace ItilReportBuilder.Core.Kpi;

/// <summary>Shared number formatting so every export reads the same.</summary>
public static class Format
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Hours(double? hours)
    {
        if (hours is not { } h || double.IsNaN(h)) return "n/a";
        if (h < 1) return $"{Math.Round(h * 60).ToString("0", Inv)} min";
        if (h < 48) return $"{h.ToString("0.0", Inv)} h";
        return $"{(h / 24).ToString("0.0", Inv)} d";
    }

    public static string Percent(double? pct) =>
        pct is { } p && !double.IsNaN(p) ? $"{p.ToString("0.0", Inv)}%" : "n/a";

    public static string Number(double n) => n.ToString("#,0", Inv);

    public static string Date(DateTime d) => d.ToString("d MMM yyyy", Inv);

    public static string TargetHours(double hours, bool twentyFourSeven)
    {
        var text = hours < 1 ? $"{(hours * 60).ToString("0", Inv)} min" : $"{hours.ToString("0.##", Inv)} h";
        return twentyFourSeven ? $"{text} (24x7)" : $"{text} (business)";
    }
}
