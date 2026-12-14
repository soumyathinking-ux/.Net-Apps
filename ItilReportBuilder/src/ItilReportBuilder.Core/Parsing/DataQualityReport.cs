namespace ItilReportBuilder.Core.Parsing;

public enum IssueSeverity { Info, Warning, Error }

/// <summary>One kind of problem found while reading rows, with a count and a few example rows.</summary>
public sealed record DataQualityIssue(IssueSeverity Severity, string Message, int Count, IReadOnlyList<int> ExampleRows);

/// <summary>What happened to every row of the source file.</summary>
public sealed class DataQualityReport
{
    private readonly Dictionary<string, (IssueSeverity severity, int count, List<int> rows)> _issues = new();

    public int SourceRows { get; internal set; }
    public int ImportedRows { get; internal set; }
    public int SkippedRows => SourceRows - ImportedRows;
    public string DateOrderUsed { get; internal set; } = "";

    public IReadOnlyList<DataQualityIssue> Issues =>
        _issues.Select(kv => new DataQualityIssue(kv.Value.severity, kv.Key, kv.Value.count, kv.Value.rows))
            .OrderByDescending(i => i.Severity)
            .ThenByDescending(i => i.Count)
            .ToList();

    internal void Add(IssueSeverity severity, string message, int row = 0, int count = 1)
    {
        if (!_issues.TryGetValue(message, out var entry))
        {
            entry = (severity, 0, new List<int>());
        }
        entry.count += count;
        if (severity != IssueSeverity.Info) ProblemCount += count;
        if (row > 0 && entry.rows.Count < 10) entry.rows.Add(row);
        _issues[message] = entry;
    }

    internal int ProblemCount { get; private set; }

    /// <summary>0-100: share of rows imported without any warning or error.</summary>
    public double Score { get; internal set; }
}
