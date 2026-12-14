using System.Globalization;
using System.Net;
using System.Text;

namespace DataProfiler.Core.Export;

/// <summary>Small, dependency-free SVG charts in Microsoft's Fluent colours, for the HTML report.</summary>
public static class SvgCharts
{
    /// <summary>Microsoft Fluent data-visualisation colours, led by the Windows accent blue.</summary>
    public static readonly string[] Palette = ["#0078D4", "#00B7C3", "#8764B8", "#FFB900", "#E3008C", "#107C10", "#D83B01", "#4F6BED", "#038387", "#C239B3"];

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string F(double v) => v.ToString("0.##", Inv);
    private static string E(string s) => WebUtility.HtmlEncode(s);

    public static string Bars(IReadOnlyList<(string Label, double Value)> items, Func<double, string> format, int width = 560, int barHeight = 22, string color = "#0078D4")
    {
        if (items.Count == 0) return "";
        var labelW = 170;
        var h = items.Count * (barHeight + 8) + 8;
        var max = Math.Max(items.Max(i => Math.Abs(i.Value)), 1e-9);
        var sb = new StringBuilder($"<svg class=\"chart\" viewBox=\"0 0 {width} {h}\" role=\"img\">");
        for (var i = 0; i < items.Count; i++)
        {
            var y = 8 + i * (barHeight + 8);
            var w = Math.Max(1, (width - labelW - 90) * Math.Abs(items[i].Value) / max);
            var label = items[i].Label.Length > 26 ? items[i].Label[..25] + "…" : items[i].Label;
            sb.Append($"<text x=\"{labelW - 8}\" y=\"{y + barHeight * 0.7}\" text-anchor=\"end\" class=\"lbl\">{E(label)}</text>");
            sb.Append($"<rect x=\"{labelW}\" y=\"{y}\" width=\"{F(w)}\" height=\"{barHeight}\" rx=\"4\" fill=\"{color}\"/>");
            sb.Append($"<text x=\"{F(labelW + w + 6)}\" y=\"{y + barHeight * 0.7}\" class=\"val\">{E(format(items[i].Value))}</text>");
        }
        return sb.Append("</svg>").ToString();
    }

    public static string Histogram(IReadOnlyList<(double Lower, double Upper, int Count)> bins, Func<double, string> format, int width = 560, int height = 200)
    {
        if (bins.Count == 0) return "";
        const int left = 44, bottom = 26, top = 10;
        var plotW = width - left - 10;
        var plotH = height - bottom - top;
        var max = Math.Max(1, bins.Max(b => b.Count));
        var bw = plotW / (double)bins.Count;
        var sb = new StringBuilder($"<svg class=\"chart\" viewBox=\"0 0 {width} {height}\" role=\"img\">");
        sb.Append($"<line x1=\"{left}\" y1=\"{top + plotH}\" x2=\"{width - 10}\" y2=\"{top + plotH}\" class=\"axis\"/>");
        for (var i = 0; i < bins.Count; i++)
        {
            var h = plotH * bins[i].Count / (double)max;
            sb.Append($"<rect x=\"{F(left + i * bw + 1)}\" y=\"{F(top + plotH - h)}\" width=\"{F(Math.Max(1, bw - 2))}\" height=\"{F(h)}\" rx=\"2\" fill=\"#0078D4\"><title>{E(format(bins[i].Lower))} – {E(format(bins[i].Upper))}: {bins[i].Count:N0}</title></rect>");
        }
        sb.Append($"<text x=\"{left}\" y=\"{height - 6}\" class=\"lbl\">{E(format(bins[0].Lower))}</text>");
        sb.Append($"<text x=\"{width - 10}\" y=\"{height - 6}\" text-anchor=\"end\" class=\"lbl\">{E(format(bins[^1].Upper))}</text>");
        sb.Append($"<text x=\"{left - 6}\" y=\"{top + 10}\" text-anchor=\"end\" class=\"lbl\">{max:N0}</text>");
        return sb.Append("</svg>").ToString();
    }

    public static string Line(IReadOnlyList<(DateTime X, double Y)> points, Func<double, string> format, bool lastPartial, int width = 760, int height = 260,
        DateTime? highlight = null)
    {
        if (points.Count == 0) return "";
        const int left = 64, right = 16, top = 16, bottom = 34;
        var plotW = width - left - right;
        var plotH = height - top - bottom;
        var min = Math.Min(0, points.Min(p => p.Y));
        var max = points.Max(p => p.Y);
        if (max <= min) max = min + 1;
        double X(int i) => left + (points.Count == 1 ? plotW / 2.0 : plotW * i / (double)(points.Count - 1));
        double Y(double v) => top + plotH - plotH * (v - min) / (max - min);

        var sb = new StringBuilder($"<svg class=\"chart\" viewBox=\"0 0 {width} {height}\" role=\"img\">");
        sb.Append("<defs><linearGradient id=\"area\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#0078D4\" stop-opacity=\"0.35\"/><stop offset=\"1\" stop-color=\"#0078D4\" stop-opacity=\"0\"/></linearGradient></defs>");
        for (var g = 0; g <= 4; g++)
        {
            var v = min + (max - min) * g / 4;
            var y = Y(v);
            sb.Append($"<line x1=\"{left}\" y1=\"{F(y)}\" x2=\"{width - right}\" y2=\"{F(y)}\" class=\"grid\"/>");
            sb.Append($"<text x=\"{left - 8}\" y=\"{F(y + 4)}\" text-anchor=\"end\" class=\"lbl\">{E(format(v))}</text>");
        }
        var full = lastPartial && points.Count > 1 ? points.Count - 1 : points.Count;
        var path = new StringBuilder();
        for (var i = 0; i < full; i++) path.Append(i == 0 ? "M" : "L").Append(F(X(i))).Append(',').Append(F(Y(points[i].Y))).Append(' ');
        if (full > 1)
        {
            sb.Append($"<path d=\"{path}L{F(X(full - 1))},{F(Y(min))} L{F(X(0))},{F(Y(min))} Z\" fill=\"url(#area)\"/>");
            sb.Append($"<path d=\"{path}\" fill=\"none\" stroke=\"#0078D4\" stroke-width=\"2.5\" stroke-linejoin=\"round\"/>");
        }
        if (full < points.Count)
            sb.Append($"<path d=\"M{F(X(full - 1))},{F(Y(points[full - 1].Y))} L{F(X(full))},{F(Y(points[full].Y))}\" stroke=\"#0078D4\" stroke-width=\"2\" stroke-dasharray=\"5 4\" fill=\"none\"/>");
        var step = Math.Max(1, (int)Math.Ceiling(points.Count / 12.0));
        for (var i = 0; i < points.Count; i++)
        {
            var isHi = highlight.HasValue && points[i].X == highlight.Value;
            sb.Append($"<circle cx=\"{F(X(i))}\" cy=\"{F(Y(points[i].Y))}\" r=\"{(isHi ? 6 : 3)}\" fill=\"{(isHi ? "#D83B01" : "#0078D4")}\"><title>{points[i].X:MMM yyyy}: {E(format(points[i].Y))}</title></circle>");
            if (i % step == 0 || i == points.Count - 1)
                sb.Append($"<text x=\"{F(X(i))}\" y=\"{height - 10}\" text-anchor=\"middle\" class=\"lbl\">{points[i].X.ToString("MMM yy", Inv)}</text>");
        }
        return sb.Append("</svg>").ToString();
    }

    public static string Heatmap(IReadOnlyList<string> names, Func<int, int, double> value, int cell = 46)
    {
        if (names.Count < 2) return "";
        var labelW = 150;
        var size = labelW + names.Count * cell + 10;
        var sb = new StringBuilder($"<svg class=\"chart\" viewBox=\"0 0 {size} {size}\" role=\"img\" style=\"max-width:{Math.Min(size, 760)}px\">");
        for (var i = 0; i < names.Count; i++)
        {
            var n = names[i].Length > 20 ? names[i][..19] + "…" : names[i];
            sb.Append($"<text x=\"{labelW - 8}\" y=\"{labelW + i * cell + cell * 0.6}\" text-anchor=\"end\" class=\"lbl\">{E(n)}</text>");
            sb.Append($"<text transform=\"translate({labelW + i * cell + cell * 0.6},{labelW - 8}) rotate(-45)\" class=\"lbl\">{E(n)}</text>");
            for (var j = 0; j < names.Count; j++)
            {
                var r = i == j ? 1 : value(i, j);
                var color = double.IsNaN(r) ? "#C8C6C4" : r >= 0 ? "#0078D4" : "#D83B01";
                var opacity = double.IsNaN(r) ? 0.3 : 0.08 + 0.92 * Math.Abs(r);
                sb.Append($"<rect x=\"{labelW + j * cell}\" y=\"{labelW + i * cell}\" width=\"{cell - 2}\" height=\"{cell - 2}\" rx=\"4\" fill=\"{color}\" fill-opacity=\"{F(opacity)}\"><title>{E(names[i])} × {E(names[j])}: {(double.IsNaN(r) ? "n/a" : r.ToString("0.00", Inv))}</title></rect>");
                if (!double.IsNaN(r))
                    sb.Append($"<text x=\"{labelW + j * cell + cell / 2 - 1}\" y=\"{labelW + i * cell + cell / 2 + 4}\" text-anchor=\"middle\" class=\"cell{(Math.Abs(r) > 0.55 ? " on" : "")}\">{r.ToString("0.0", Inv)}</text>");
            }
        }
        return sb.Append("</svg>").ToString();
    }

    public static string Gauge(double score, int size = 160)
    {
        var r = size / 2.0 - 12;
        var c = size / 2.0;
        var circumference = 2 * Math.PI * r;
        var dash = circumference * Math.Clamp(score, 0, 100) / 100;
        var color = score >= 90 ? "#107C10" : score >= 75 ? "#0078D4" : score >= 60 ? "#FFB900" : "#D13438";
        return $"<svg class=\"gauge\" viewBox=\"0 0 {size} {size}\" width=\"{size}\" height=\"{size}\">" +
               $"<circle cx=\"{F(c)}\" cy=\"{F(c)}\" r=\"{F(r)}\" fill=\"none\" stroke=\"rgba(127,127,127,.2)\" stroke-width=\"12\"/>" +
               $"<circle cx=\"{F(c)}\" cy=\"{F(c)}\" r=\"{F(r)}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"12\" stroke-linecap=\"round\" stroke-dasharray=\"{F(dash)} {F(circumference)}\" transform=\"rotate(-90 {F(c)} {F(c)})\"/>" +
               $"<text x=\"{F(c)}\" y=\"{F(c + 4)}\" text-anchor=\"middle\" class=\"gnum\">{score:0}</text>" +
               $"<text x=\"{F(c)}\" y=\"{F(c + 26)}\" text-anchor=\"middle\" class=\"lbl\">out of 100</text></svg>";
    }
}
