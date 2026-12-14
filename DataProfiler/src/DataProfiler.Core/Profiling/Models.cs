using System.Text.Json.Serialization;
using DataProfiler.Core.Insights;
using DataProfiler.Core.Values;

namespace DataProfiler.Core.Profiling;

/// <summary>The storage type a column's values were read as.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DataKind
{
    Empty,
    Boolean,
    Number,
    Date,
    Text,
}

/// <summary>What a column means, which drives the checks and charts it gets.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ColumnRole
{
    Empty,
    Constant,
    Identifier,
    Measure,
    Currency,
    Percentage,
    Flag,
    Category,
    Date,
    Timestamp,
    FreeText,
    Email,
    Url,
    Phone,
    Code,
}

public sealed record ValueCount(string Value, int Count, double Share);

public sealed record HistogramBin(double Lower, double Upper, int Count);

public sealed record MonthCount(DateTime Month, int Count);

public sealed class NumericStats
{
    public double Min { get; init; }
    public double Max { get; init; }
    public double Mean { get; init; }
    public double Median { get; init; }
    public double StdDev { get; init; }
    public double Q1 { get; init; }
    public double Q3 { get; init; }
    public double Sum { get; init; }
    public double Skewness { get; init; }
    public int Zeros { get; init; }
    public int Negatives { get; init; }
    public bool AllIntegers { get; init; }
    public double LowerFence { get; init; }
    public double UpperFence { get; init; }
    /// <summary>Values outside 1.5 × IQR from the quartiles.</summary>
    public int Outliers { get; init; }
    /// <summary>Values outside 3 × IQR from the quartiles.</summary>
    public int ExtremeOutliers { get; init; }
    public IReadOnlyList<double> OutlierExamples { get; init; } = [];
    public IReadOnlyList<HistogramBin> Histogram { get; init; } = [];
}

public sealed class DateStats
{
    public DateTime Min { get; init; }
    public DateTime Max { get; init; }
    public double SpanDays => (Max - Min).TotalDays;
    public bool HasTime { get; init; }
    public int FutureCount { get; init; }
    public int VeryOldCount { get; init; }
    public double WeekendShare { get; init; }
    public DateOrder OrderUsed { get; init; }
    public bool OrderAmbiguous { get; init; }
    public bool OrderMixed { get; init; }
    public bool HasNumericDates { get; init; }
    /// <summary>Earliest and latest dates once a handful of future or placeholder dates are set aside.</summary>
    public DateTime CoreMin { get; init; }
    public DateTime CoreMax { get; init; }
    public IReadOnlyList<MonthCount> ByMonth { get; init; } = [];
    /// <summary>Calendar months with no rows between the first and last month.</summary>
    public IReadOnlyList<DateTime> EmptyMonths { get; init; } = [];
}

public sealed class TextStats
{
    public int MinLength { get; init; }
    public int MaxLength { get; init; }
    public double AvgLength { get; init; }
    public int LeadingTrailingSpaces { get; init; }
    /// <summary>Values that differ only by case or spacing, e.g. "East", "east " and "EAST".</summary>
    public IReadOnlyList<VariantGroup> Variants { get; init; } = [];
    public int VariantRows { get; init; }
}

public sealed record VariantGroup(string Canonical, IReadOnlyList<string> Spellings, int Rows);

/// <summary>Everything learned about one column.</summary>
public sealed class ColumnProfile
{
    public required string Name { get; init; }
    public int Index { get; init; }
    public DataKind Kind { get; init; }
    public ColumnRole Role { get; init; }
    public int Rows { get; init; }
    /// <summary>Blank cells plus placeholders such as "N/A".</summary>
    public int Missing { get; init; }
    /// <summary>The part of <see cref="Missing"/> that was written as a placeholder, e.g. "N/A" or "-".</summary>
    public int Placeholders { get; init; }
    public IReadOnlyList<string> PlaceholderExamples { get; init; } = [];
    public int Present => Rows - Missing;
    public double MissingShare => Rows == 0 ? 0 : Missing / (double)Rows;
    public int Distinct { get; init; }
    public double UniqueShare => Present == 0 ? 0 : Distinct / (double)Present;
    /// <summary>Values that don't fit the column's type, e.g. "twelve" in a number column.</summary>
    public int Invalid { get; init; }
    public IReadOnlyList<string> InvalidExamples { get; init; } = [];
    /// <summary>Repeated values in a column that looks like an identifier.</summary>
    public int DuplicateIds { get; init; }
    /// <summary>Share of present values that read as numbers, even in a text column.</summary>
    public double NumberLikeShare { get; init; }
    public string? Currency { get; init; }
    public IReadOnlyList<ValueCount> TopValues { get; init; } = [];
    public NumericStats? Numeric { get; init; }
    public DateStats? Dates { get; init; }
    public TextStats? Text { get; init; }
    public string TypeLabel => RoleLabel(Role, Kind);

    [JsonIgnore] internal double?[] Numbers { get; init; } = [];
    [JsonIgnore] internal DateTime?[] DateValues { get; init; } = [];
    /// <summary>Trimmed, case-folded text keys used for grouping.</summary>
    [JsonIgnore] internal string?[] Keys { get; init; } = [];
    /// <summary>Display text for each row's value.</summary>
    [JsonIgnore] internal string?[] Display { get; init; } = [];

    public static string RoleLabel(ColumnRole role, DataKind kind) => role switch
    {
        ColumnRole.Empty => "Empty",
        ColumnRole.Constant => "Constant",
        ColumnRole.Identifier => "Identifier",
        ColumnRole.Measure => kind == DataKind.Number ? "Number" : "Measure",
        ColumnRole.Currency => "Amount",
        ColumnRole.Percentage => "Percentage",
        ColumnRole.Flag => "Yes / No",
        ColumnRole.Category => "Category",
        ColumnRole.Date => "Date",
        ColumnRole.Timestamp => "Date & time",
        ColumnRole.FreeText => "Free text",
        ColumnRole.Email => "Email",
        ColumnRole.Url => "Web link",
        ColumnRole.Phone => "Phone",
        ColumnRole.Code => "Code / label",
        _ => kind.ToString(),
    };

    public bool IsMeasure => Role is ColumnRole.Measure or ColumnRole.Currency or ColumnRole.Percentage;
    public bool IsCategory => Role is ColumnRole.Category or ColumnRole.Flag;
    public bool IsDate => Role is ColumnRole.Date or ColumnRole.Timestamp;
}

public sealed record Correlation(string ColumnA, string ColumnB, double R, int Pairs)
{
    public string Strength => Math.Abs(R) switch
    {
        >= 0.9 => "very strong",
        >= 0.7 => "strong",
        >= 0.5 => "moderate",
        >= 0.3 => "weak",
        _ => "negligible",
    };
}

/// <summary>How much a measure differs between the groups of a category (correlation ratio, η²).</summary>
public sealed record CategoryEffect(string Category, string Measure, double EtaSquared,
    string HighestGroup, double HighestMean, string LowestGroup, double LowestMean, int Groups);

public sealed record SeriesPoint(DateTime Month, double Value, int Rows);

public sealed record DriverContribution(string Category, string Group, double Before, double After, double Change, double ShareOfChange);

/// <summary>A month-by-month view of one measure (or the row count) over a date column.</summary>
public sealed class TrendSeries
{
    public required string DateColumn { get; init; }
    /// <summary>The measure column, or null for a count of rows.</summary>
    public string? Measure { get; init; }
    public string Aggregation { get; init; } = "Sum";
    public string? Currency { get; init; }
    public bool IsPercent { get; init; }
    public IReadOnlyList<SeriesPoint> Points { get; init; } = [];
    public bool LastMonthPartial { get; init; }
    /// <summary>Average change per month, as a share of the average month (from a straight-line fit).</summary>
    public double MonthlyGrowth { get; init; }
    public TrendMove? BiggestDrop { get; init; }
    public TrendMove? BiggestRise { get; init; }
    /// <summary>Extreme values (likely typing errors) left out so they don't fake a spike.</summary>
    public int ExtremesLeftOut { get; init; }
    public string Label => Measure is null ? "Rows" : $"{Aggregation} of {Measure}";
}

public sealed class TrendMove
{
    public DateTime Month { get; init; }
    public double Before { get; init; }
    public double After { get; init; }
    public double ChangeShare => Before == 0 ? 0 : (After - Before) / Math.Abs(Before);
    public IReadOnlyList<DriverContribution> Drivers { get; init; } = [];
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ChartKind
{
    Histogram,
    Bar,
    Line,
    Scatter,
    Heatmap,
    Donut,
}

public sealed record ChartSuggestion(ChartKind Kind, string Title, IReadOnlyList<string> Columns, string Reason);

public sealed record QualityScore(double Overall, double Completeness, double Validity, double Uniqueness, double Consistency, double IssuePenalty = 0)
{
    public string Grade => Overall switch
    {
        >= 90 => "Excellent",
        >= 75 => "Good",
        >= 60 => "Fair",
        _ => "Needs work",
    };
}

/// <summary>The full profile of a file.</summary>
public sealed class DatasetProfile
{
    public required string Source { get; init; }
    public required string Format { get; init; }
    public DateTime ProfiledAt { get; init; } = DateTime.Now;
    public TimeSpan Elapsed { get; set; }
    public int Rows { get; init; }
    public long TotalRows { get; init; }
    public bool IsSampled => TotalRows > Rows;
    public int ColumnCount => Columns.Count;
    public IReadOnlyList<ColumnProfile> Columns { get; init; } = [];
    public int DuplicateRows { get; init; }
    public IReadOnlyList<int> DuplicateRowExamples { get; init; } = [];
    public int EmptyColumns { get; init; }
    public double CompletenessShare { get; init; }
    public QualityScore Quality { get; set; } = new(0, 0, 0, 0, 0);
    public IReadOnlyList<string> KeyCandidates { get; init; } = [];
    public IReadOnlyList<Correlation> Correlations { get; init; } = [];
    public IReadOnlyList<CategoryEffect> CategoryEffects { get; init; } = [];
    public IReadOnlyList<TrendSeries> Trends { get; init; } = [];
    public IReadOnlyList<ChartSuggestion> Charts { get; init; } = [];
    public IReadOnlyList<Insight> Insights { get; set; } = [];
    public string Domain { get; init; } = "general";
    public string ExecutiveSummary { get; set; } = "";
    public IReadOnlyList<string> LoadNotes { get; init; } = [];
    public IReadOnlyList<string> NumericMeasures { get; init; } = [];

    /// <summary>The first rows of the file, for previews. Not exported to JSON.</summary>
    [JsonIgnore] public IReadOnlyList<string> Headers { get; init; } = [];
    [JsonIgnore] public IReadOnlyList<object?[]> PreviewRows { get; init; } = [];

    public ColumnProfile? Column(string name) => Columns.FirstOrDefault(c => c.Name == name);

    public int InsightCount(Severity s) => Insights.Count(i => i.Severity == s);
}
