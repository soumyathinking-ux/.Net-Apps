namespace ItilReportBuilder.Core.Models;

/// <summary>One incident after import and normalisation.</summary>
public sealed record Ticket
{
    public required string Id { get; init; }
    public required DateTime Opened { get; init; }
    public Priority Priority { get; init; } = Priority.Unknown;
    public TicketStatus Status { get; init; } = TicketStatus.Unknown;
    public string Category { get; init; } = "";
    public string AssignmentGroup { get; init; } = "";
    public string Service { get; init; } = "";
    public string Channel { get; init; } = "";
    public DateTime? Responded { get; init; }
    public DateTime? Resolved { get; init; }
    public DateTime? Closed { get; init; }
    public int? ReopenCount { get; init; }
    public int? ReassignmentCount { get; init; }

    /// <summary>SLA flag taken from the source file, when the file has one.</summary>
    public bool? SlaMetFromFile { get; init; }

    /// <summary>1-based row number in the source file (header = row 1), for data-quality messages.</summary>
    public int SourceRow { get; init; }

    public bool IsCancelled => Status == TicketStatus.Cancelled;

    /// <summary>When the ticket stopped being worked: resolved time, else closed time.</summary>
    public DateTime? EffectiveResolved => Resolved ?? Closed;

    public TimeSpan? ResolutionTime => EffectiveResolved is { } r ? r - Opened : null;
    public TimeSpan? ResponseTime => Responded is { } r ? r - Opened : null;
}
