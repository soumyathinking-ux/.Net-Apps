using DataProfiler.Core.Insights;
using DataProfiler.Core.Profiling;
using DataProfiler.Core.Values;
using OxyPlot;
using Wpf.Ui.Controls;

namespace DataProfiler.App.ViewModels;

public enum PageKey { Home, Overview, Findings, Columns, Relationships, Trends, Data, Settings }

public sealed record PageItem(PageKey Key, string Title, SymbolRegular Symbol, bool NeedsData);

public sealed record Kpi(string Label, string Value, string Note);

public sealed record Fact(string Label, string Value);

public sealed record QualityPart(string Label, double Share)
{
    public string Text => NumberFormat.Pct(Share);
    public double Percent => Math.Round(Share * 100, 1);
}

/// <summary>A finding as shown on screen. Severity is a string so XAML triggers can match it.</summary>
public sealed class InsightItem(Insight i)
{
    public string Severity { get; } = i.Severity.ToString();
    public string SeverityLabel { get; } = i.SeverityLabel;
    public string Area { get; } = i.AreaLabel;
    public string Title { get; } = i.Title;
    public string Detail { get; } = i.Detail;
    public string Recommendation { get; } = i.Recommendation;
    public string Columns { get; } = i.Columns.Count == 0 ? "" : string.Join(" · ", i.Columns);
    public bool HasColumns => Columns.Length > 0;
    public IReadOnlyList<string> ColumnNames { get; } = i.Columns;
}

public sealed class ColumnItem(ColumnProfile c)
{
    public ColumnProfile Profile { get; } = c;
    public string Name => Profile.Name;
    public string Type => Profile.TypeLabel;
    public string Missing => NumberFormat.Pct(Profile.MissingShare);
    public double MissingShare => Profile.MissingShare;
    public string Distinct => NumberFormat.Count(Profile.Distinct);
    public bool HasIssue => Profile.Invalid > 0 || Profile.MissingShare >= 0.1 || Profile.DuplicateIds > 0 || Profile.Text is { VariantRows: > 0 };
}

public sealed record HeatCell(string Text, string Tooltip, System.Windows.Media.Brush Fill, System.Windows.Media.Brush Foreground, bool IsHeader);

public sealed record EffectItem(string Title, string Detail, double Share)
{
    public string ShareText => NumberFormat.Pct(Share, 0);
    public double Percent => Share * 100;
}

public sealed record DriverItem(string Group, string Change, double Share)
{
    public double Percent => Math.Clamp(Share, 0, 1) * 100;
}

public sealed class TrendItem(TrendSeries t)
{
    public TrendSeries Series { get; } = t;
    public string Title { get; } = t.Measure is null ? $"Rows per month by {t.DateColumn}" : $"{(t.Aggregation == "Sum" ? "Total" : t.Aggregation)} {t.Measure} by {t.DateColumn}";
    public override string ToString() => Title;
}

public sealed record ChartIdea(string Kind, string Title, string Reason, SymbolRegular Symbol);

public sealed record SampleItem(string FileName, string Title, string Description, string Format, SymbolRegular Symbol);

public sealed class ChartHolder(string title, PlotModel model)
{
    public string Title { get; } = title;
    public PlotModel Model { get; } = model;
}

public sealed record FilterChip(string Key, string Label);
