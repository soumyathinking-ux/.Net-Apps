using System.Text.Json.Serialization;

namespace DataProfiler.Core.Insights;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Severity
{
    /// <summary>Would make a report wrong if left alone.</summary>
    Critical,
    /// <summary>Worth fixing before the data is relied on.</summary>
    Warning,
    /// <summary>A business signal worth acting on.</summary>
    Opportunity,
    /// <summary>Useful context.</summary>
    Info,
    /// <summary>Something that checks out.</summary>
    Good,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InsightArea
{
    Quality,
    Structure,
    Distribution,
    Relationship,
    Trend,
}

/// <summary>One finding, written the way a consultant would say it.</summary>
public sealed record Insight(
    Severity Severity,
    InsightArea Area,
    string Title,
    string Detail,
    string Recommendation,
    IReadOnlyList<string> Columns,
    double Weight)
{
    public string SeverityLabel => Severity switch
    {
        Severity.Critical => "Critical",
        Severity.Warning => "Warning",
        Severity.Opportunity => "Business signal",
        Severity.Info => "Note",
        Severity.Good => "Looks good",
        _ => Severity.ToString(),
    };

    public string AreaLabel => Area switch
    {
        InsightArea.Quality => "Data quality",
        InsightArea.Structure => "Structure",
        InsightArea.Distribution => "Distribution",
        InsightArea.Relationship => "Relationships",
        InsightArea.Trend => "Trends",
        _ => Area.ToString(),
    };
}
