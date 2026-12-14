using ItilReportBuilder.Core.Models;
using ItilReportBuilder.Core.Parsing;

namespace ItilReportBuilder.Core.Kpi;

public enum Rag { None, Green, Amber, Red }

/// <summary>A headline number with its red/amber/green state.</summary>
public sealed record KpiTile(string Key, string Name, string Value, string Detail, Rag Rag, string Definition);

public sealed record KpiSummary
{
    public int Opened { get; init; }
    public int Resolved { get; init; }
    public int Cancelled { get; init; }
    public int BacklogStart { get; init; }
    public int BacklogEnd { get; init; }
    public double? MttrMeanHours { get; init; }
    public double? MttrMedianHours { get; init; }
    public double? MttrP90Hours { get; init; }
    public double? ResponseMeanHours { get; init; }
    public double? ResponseMedianHours { get; init; }
    public double? ResponseSlaPercent { get; init; }
    public double? ResolutionSlaPercent { get; init; }
    public int ResolutionSlaMeasured { get; init; }
    public int ResolutionSlaBreached { get; init; }
    public int ResponseSlaMeasured { get; init; }
    public double? ReopenRatePercent { get; init; }
    public double? FirstTimeFixPercent { get; init; }
    public int OpenPastResolutionTarget { get; init; }
}

public sealed record BreakdownRow(
    string Name,
    int Opened,
    int Resolved,
    int Backlog,
    double SharePercent,
    double? MttrMedianHours,
    double? ResolutionSlaPercent,
    double? ResponseSlaPercent);

public sealed record Breakdown(string Dimension, IReadOnlyList<BreakdownRow> Rows);

public sealed record TrendPoint(
    string Label,
    DateTime Start,
    DateTime End,
    int Opened,
    int Resolved,
    int BacklogAtEnd,
    double? ResolutionSlaPercent,
    double? MttrMedianHours);

public sealed record AgingBucket(string Label, int Count, IReadOnlyDictionary<Priority, int> ByPriority);

public sealed record PrioritySla(
    Priority Priority,
    string ResponseTarget,
    string ResolutionTarget,
    int Opened,
    int Resolved,
    double? ResponseSlaPercent,
    double? ResolutionSlaPercent,
    double? MttrMedianHours,
    int OpenPastTarget);

/// <summary>Everything a report shows. Exporters and the dashboard only read this.</summary>
public sealed record KpiReport
{
    public required string Title { get; init; }
    public required string Organisation { get; init; }
    public required string SourceName { get; init; }
    public required DateTime PeriodStart { get; init; }

    /// <summary>Exclusive end of the period (midnight after the last day).</summary>
    public required DateTime PeriodEnd { get; init; }

    public required DateTime GeneratedAt { get; init; }
    public required KpiSummary Summary { get; init; }
    public required IReadOnlyList<KpiTile> Tiles { get; init; }
    public required IReadOnlyList<PrioritySla> SlaByPriority { get; init; }
    public required IReadOnlyList<Breakdown> Breakdowns { get; init; }
    public required IReadOnlyList<TrendPoint> Trend { get; init; }
    public required string TrendGranularity { get; init; }
    public required IReadOnlyList<AgingBucket> Aging { get; init; }
    public required IReadOnlyList<string> Highlights { get; init; }
    public required DataQualityReport Quality { get; init; }
    public required ReportSettings Settings { get; init; }
    public required int TicketsInFile { get; init; }

    public DateTime PeriodLastDay => PeriodEnd.AddDays(-1);
    public string PeriodLabel => $"{Format.Date(PeriodStart)} to {Format.Date(PeriodLastDay)}";

    public Breakdown? BreakdownFor(string dimension) => Breakdowns.FirstOrDefault(b => b.Dimension == dimension);
}
