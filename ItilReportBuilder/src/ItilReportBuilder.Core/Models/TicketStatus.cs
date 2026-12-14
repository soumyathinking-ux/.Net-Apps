namespace ItilReportBuilder.Core.Models;

/// <summary>Lifecycle state, normalised to a small ITIL-style set.</summary>
public enum TicketStatus
{
    Unknown = 0,
    Open,
    OnHold,
    Resolved,
    Closed,
    Cancelled,
}

public static class TicketStatusExtensions
{
    public static bool IsTerminal(this TicketStatus s) =>
        s is TicketStatus.Resolved or TicketStatus.Closed or TicketStatus.Cancelled;
}
