using System.Globalization;
using System.Net;
using System.Text;

namespace ItilReportBuilder.Core.Charts;

public sealed record ChartSeries(string Name, IReadOnlyList<double?> Values, string Color);

/// <summary>
/// Small, dependency-free SVG charts shared by the HTML and PDF reports.
/// Light theme, thin marks, recessive grid, one y-axis per chart, a legend only
/// when there is more than one series, and a hover title on every mark.
/// </summary>
public static class SvgCharts
{
    // Validated reference palette (categorical slots 1-2) and text/grid inks.
    public const string Series1 = "#257de0";
    public const string Series2 = "#f47230";
    public const string TextPrimary = "#191919";
    public const string TextSecondary = "#666666";
    public const string Grid = "#e6e6e6";
    public const string Axis = "#bdbdbd";
    public const string TargetLine = "#191919";

    private const string Font = "font-family=\"Segoe UI, Arial, Helvetica, sans-serif\"";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string N(double v) => v.ToString("0.##", Inv);

    /// <summary>Percentages always show one decimal place so labels line up; counts show as whole numbers.</summary>
    private static string ValueLabel(double v, string suffix) =>
        suffix == "%" ? v.ToString("0.0", Inv) : v.ToString("#,0.##", Inv);
    private static string E(string s) => WebUtility.HtmlEncode(s);

    /// <summary>Line chart over category labels (e.g. weeks), one or more series.</summary>
    public static string Line(IReadOnlyList<string> labels, IReadOnlyList<ChartSeries> series, string yTitle, int width = 680, int height = 280, string valueSuffix = "")
    {
        var sb = Begin(width, height, out var plot);
        var legendHeight = series.Count > 1 ? 22 : 0;
        plot = plot with { Top = plot.Top + legendHeight };

        var max = series.SelectMany(s => s.Values).Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(0).Max();
        var ticks = NiceTicks(0, max <= 0 ? 1 : max, 5);
        var yMax = ticks[^1];
        YAxis(sb, plot, ticks, yMax, yTitle, valueSuffix);

        var count = labels.Count;
        double X(int i) => count <= 1 ? plot.Left + plot.Width / 2 : plot.Left + plot.Width * i / (count - 1);
        double Y(double v) => plot.Bottom - plot.Height * v / yMax;

        XLabels(sb, plot, labels, X);
        if (series.Count > 1) Legend(sb, plot.Left, plot.Top - legendHeight - 4, series.Select(s => (s.Name, s.Color)));

        foreach (var s in series)
        {
            var path = new StringBuilder();
            var penDown = false;
            for (var i = 0; i < count && i < s.Values.Count; i++)
            {
                if (s.Values[i] is not { } v) { penDown = false; continue; }
                path.Append(penDown ? " L " : "M ").Append(N(X(i))).Append(' ').Append(N(Y(v)));
                penDown = true;
            }
            sb.Append($"<path d=\"{path}\" fill=\"none\" stroke=\"{s.Color}\" stroke-width=\"2\" stroke-linejoin=\"round\" stroke-linecap=\"round\"/>");

            // Markers only when points are few enough to read; every point keeps a hover target.
            var showMarkers = count <= 16;
            for (var i = 0; i < count && i < s.Values.Count; i++)
            {
                if (s.Values[i] is not { } v) continue;
                var tip = $"{E(s.Name)}, {E(labels[i])}: {N(v)}{E(valueSuffix)}";
                if (showMarkers)
                    sb.Append($"<circle cx=\"{N(X(i))}\" cy=\"{N(Y(v))}\" r=\"4\" fill=\"{s.Color}\" stroke=\"#ffffff\" stroke-width=\"2\"><title>{tip}</title></circle>");
                else
                    sb.Append($"<circle cx=\"{N(X(i))}\" cy=\"{N(Y(v))}\" r=\"6\" fill=\"transparent\"><title>{tip}</title></circle>");
            }
        }

        return End(sb);
    }

    /// <summary>Vertical bars, one series, with an optional dashed target line.</summary>
    public static string Columns(IReadOnlyList<string> labels, IReadOnlyList<double?> values, string yTitle, string color = Series1,
        double? target = null, string? targetLabel = null, double? fixedMax = null, string valueSuffix = "", int width = 680, int height = 280)
    {
        var sb = Begin(width, height, out var plot);
        if (target is not null) plot = plot with { Top = plot.Top + 18 }; // Room for the target key.
        var max = values.Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(0).Max();
        if (target is { } t) max = Math.Max(max, t);
        var ticks = fixedMax is { } fm ? NiceTicks(0, fm, 5) : NiceTicks(0, max <= 0 ? 1 : max, 5);
        var yMax = ticks[^1];
        YAxis(sb, plot, ticks, yMax, yTitle, valueSuffix);

        var count = Math.Max(1, labels.Count);
        var slot = plot.Width / count;
        var barWidth = Math.Min(56, slot * 0.6);
        double Cx(int i) => plot.Left + slot * (i + 0.5);
        double Y(double v) => plot.Bottom - plot.Height * Math.Min(v, yMax) / yMax;

        XLabels(sb, plot, labels, Cx);
        for (var i = 0; i < labels.Count; i++)
        {
            if (values[i] is not { } v) continue;
            var x = Cx(i) - barWidth / 2;
            var y = Y(v);
            sb.Append($"<path d=\"{TopRoundedBar(x, y, barWidth, plot.Bottom - y)}\" fill=\"{color}\"><title>{E(labels[i])}: {N(v)}{E(valueSuffix)}</title></path>");
            // Value inside the top of tall bars (clear of any target line), above short ones.
            var inside = plot.Bottom - y >= 26;
            var labelY = inside ? y + 15 : y - 6;
            var labelFill = inside ? "#ffffff" : TextPrimary;
            sb.Append($"<text x=\"{N(Cx(i))}\" y=\"{N(labelY)}\" text-anchor=\"middle\" font-size=\"11\" font-weight=\"600\" fill=\"{labelFill}\" {Font}>{ValueLabel(v, valueSuffix)}{E(valueSuffix)}</text>");
        }

        if (target is { } tv)
        {
            var ty = Y(tv);
            sb.Append($"<line x1=\"{N(plot.Left)}\" x2=\"{N(plot.Right)}\" y1=\"{N(ty)}\" y2=\"{N(ty)}\" stroke=\"{TargetLine}\" stroke-width=\"1.5\" stroke-dasharray=\"5 4\"/>");
            var ky = plot.Top - 12;
            sb.Append($"<line x1=\"{N(plot.Left)}\" x2=\"{N(plot.Left + 22)}\" y1=\"{N(ky)}\" y2=\"{N(ky)}\" stroke=\"{TargetLine}\" stroke-width=\"1.5\" stroke-dasharray=\"5 4\"/>");
            sb.Append($"<text x=\"{N(plot.Left + 28)}\" y=\"{N(ky + 4)}\" font-size=\"11\" fill=\"{TextPrimary}\" {Font}>{E(targetLabel ?? "Target")}</text>");
        }

        return End(sb);
    }

    /// <summary>Horizontal bars for ranked categories (labels on the left).</summary>
    public static string HorizontalBars(IReadOnlyList<string> labels, IReadOnlyList<double> values, string color = Series1,
        string valueSuffix = "", int width = 680, int? height = null)
    {
        var rowHeight = 26;
        var h = height ?? Math.Max(80, 20 + rowHeight * labels.Count);
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {width} {h}\" width=\"{width}\" height=\"{h}\" role=\"img\">");
        var labelWidth = 190.0;
        var left = labelWidth + 8;
        var right = width - 56.0;
        var max = values.DefaultIfEmpty(0).Max();
        if (max <= 0) max = 1;

        for (var i = 0; i < labels.Count; i++)
        {
            var y = 10 + i * rowHeight;
            var w = (right - left) * values[i] / max;
            var label = labels[i].Length > 30 ? labels[i][..29] + "…" : labels[i];
            sb.Append($"<text x=\"{N(labelWidth)}\" y=\"{N(y + 13)}\" text-anchor=\"end\" font-size=\"12\" fill=\"{TextPrimary}\" {Font}><title>{E(labels[i])}</title>{E(label)}</text>");
            if (w > 0)
                sb.Append($"<path d=\"{RightRoundedBar(left, y + 3, w, rowHeight - 10)}\" fill=\"{color}\"><title>{E(labels[i])}: {N(values[i])}{E(valueSuffix)}</title></path>");
            sb.Append($"<text x=\"{N(left + w + 6)}\" y=\"{N(y + 13)}\" font-size=\"11\" fill=\"{TextSecondary}\" {Font}>{ValueLabel(values[i], valueSuffix)}{E(valueSuffix)}</text>");
        }
        sb.Append($"<line x1=\"{N(left)}\" x2=\"{N(left)}\" y1=\"6\" y2=\"{N(h - 6)}\" stroke=\"{Axis}\" stroke-width=\"1\"/>");
        sb.Append("</svg>");
        return sb.ToString();
    }

    // ---------- building blocks ----------

    private sealed record Plot(double Left, double Top, double Right, double Bottom)
    {
        public double Width => Right - Left;
        public double Height => Bottom - Top;
    }

    private static StringBuilder Begin(int width, int height, out Plot plot)
    {
        plot = new Plot(52, 16, width - 16, height - 40);
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {width} {height}\" width=\"{width}\" height=\"{height}\" role=\"img\">");
        return sb;
    }

    private static string End(StringBuilder sb) => sb.Append("</svg>").ToString();

    private static void YAxis(StringBuilder sb, Plot plot, double[] ticks, double yMax, string title, string suffix)
    {
        foreach (var t in ticks)
        {
            var y = plot.Bottom - plot.Height * t / yMax;
            var stroke = t == 0 ? Axis : Grid;
            sb.Append($"<line x1=\"{N(plot.Left)}\" x2=\"{N(plot.Right)}\" y1=\"{N(y)}\" y2=\"{N(y)}\" stroke=\"{stroke}\" stroke-width=\"1\"/>");
            sb.Append($"<text x=\"{N(plot.Left - 8)}\" y=\"{N(y + 4)}\" text-anchor=\"end\" font-size=\"11\" fill=\"{TextSecondary}\" {Font}>{N(t)}{E(suffix)}</text>");
        }
        if (!string.IsNullOrEmpty(title))
            sb.Append($"<text x=\"12\" y=\"{N(plot.Top + plot.Height / 2)}\" transform=\"rotate(-90 12 {N(plot.Top + plot.Height / 2)})\" text-anchor=\"middle\" font-size=\"11\" fill=\"{TextSecondary}\" {Font}>{E(title)}</text>");
    }

    private static void XLabels(StringBuilder sb, Plot plot, IReadOnlyList<string> labels, Func<int, double> x)
    {
        if (labels.Count == 0) return;
        // Keep labels from colliding: roughly 70px per label.
        var maxLabels = Math.Max(2, (int)(plot.Width / 70));
        var step = (int)Math.Ceiling(labels.Count / (double)maxLabels);
        for (var i = 0; i < labels.Count; i += step)
            sb.Append($"<text x=\"{N(x(i))}\" y=\"{N(plot.Bottom + 18)}\" text-anchor=\"middle\" font-size=\"11\" fill=\"{TextSecondary}\" {Font}>{E(labels[i])}</text>");
    }

    private static void Legend(StringBuilder sb, double x, double y, IEnumerable<(string name, string color)> items)
    {
        var cx = x;
        foreach (var (name, color) in items)
        {
            sb.Append($"<line x1=\"{N(cx)}\" x2=\"{N(cx + 16)}\" y1=\"{N(y + 8)}\" y2=\"{N(y + 8)}\" stroke=\"{color}\" stroke-width=\"3\" stroke-linecap=\"round\"/>");
            sb.Append($"<text x=\"{N(cx + 22)}\" y=\"{N(y + 12)}\" font-size=\"12\" fill=\"{TextPrimary}\" {Font}>{E(name)}</text>");
            cx += 34 + name.Length * 6.8;
        }
    }

    /// <summary>A bar with 4px rounded top corners and a square base on the axis.</summary>
    private static string TopRoundedBar(double x, double y, double w, double h)
    {
        if (h <= 0) return "";
        var r = Math.Min(4, Math.Min(w / 2, h));
        return $"M {N(x)} {N(y + h)} L {N(x)} {N(y + r)} Q {N(x)} {N(y)} {N(x + r)} {N(y)} L {N(x + w - r)} {N(y)} Q {N(x + w)} {N(y)} {N(x + w)} {N(y + r)} L {N(x + w)} {N(y + h)} Z";
    }

    /// <summary>A horizontal bar with 4px rounded right corners and a square base on the axis.</summary>
    private static string RightRoundedBar(double x, double y, double w, double h)
    {
        var r = Math.Min(4, Math.Min(h / 2, w));
        return $"M {N(x)} {N(y)} L {N(x + w - r)} {N(y)} Q {N(x + w)} {N(y)} {N(x + w)} {N(y + r)} L {N(x + w)} {N(y + h - r)} Q {N(x + w)} {N(y + h)} {N(x + w - r)} {N(y + h)} L {N(x)} {N(y + h)} Z";
    }

    /// <summary>Round tick values (1, 2, 2.5, 5 x 10^n) from min to at least max.</summary>
    public static double[] NiceTicks(double min, double max, int count)
    {
        if (max <= min) max = min + 1;
        var range = max - min;
        var rough = range / Math.Max(1, count);
        var mag = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        var norm = rough / mag;
        var step = (norm <= 1 ? 1 : norm <= 2 ? 2 : norm <= 2.5 ? 2.5 : norm <= 5 ? 5 : 10) * mag;
        var start = Math.Floor(min / step) * step;
        var ticks = new List<double>();
        for (var v = start; v < max + step * 0.999; v += step) ticks.Add(Math.Round(v, 10));
        if (ticks.Count < 2) ticks.Add(start + step);
        return ticks.ToArray();
    }
}
