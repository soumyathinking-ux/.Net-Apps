namespace ItilReportBuilder.Core.Models;

/// <summary>The fields the app understands in an incident export.</summary>
public enum TicketField
{
    Id,
    Opened,
    Priority,
    Status,
    Category,
    AssignmentGroup,
    Service,
    Channel,
    Responded,
    Resolved,
    Closed,
    ReopenCount,
    ReassignmentCount,
    SlaMet,
}

public enum FieldKind { Text, Date, Number, Flag }

public sealed record FieldInfo(TicketField Field, string DisplayName, string Description, bool Required, FieldKind Kind);

public static class TicketFields
{
    public static IReadOnlyList<FieldInfo> All { get; } =
    [
        new(TicketField.Id, "Ticket ID", "Unique incident number, e.g. INC0010001", true, FieldKind.Text),
        new(TicketField.Opened, "Opened", "When the incident was logged", true, FieldKind.Date),
        new(TicketField.Priority, "Priority", "P1-P5, 1-5, Critical/High/... or Highest/Lowest", true, FieldKind.Text),
        new(TicketField.Status, "Status", "Open, In progress, On hold, Resolved, Closed, Cancelled", false, FieldKind.Text),
        new(TicketField.Category, "Category", "Category or request type", false, FieldKind.Text),
        new(TicketField.AssignmentGroup, "Assignment group", "Resolver team or queue", false, FieldKind.Text),
        new(TicketField.Service, "Service", "Business service, application or configuration item", false, FieldKind.Text),
        new(TicketField.Channel, "Channel", "How it was reported: phone, email, portal, chat...", false, FieldKind.Text),
        new(TicketField.Responded, "First response", "First response or acknowledgement time", false, FieldKind.Date),
        new(TicketField.Resolved, "Resolved", "When the incident was resolved", false, FieldKind.Date),
        new(TicketField.Closed, "Closed", "When the incident was closed", false, FieldKind.Date),
        new(TicketField.ReopenCount, "Reopen count", "Times the incident was reopened", false, FieldKind.Number),
        new(TicketField.ReassignmentCount, "Reassignment count", "Times it moved between groups", false, FieldKind.Number),
        new(TicketField.SlaMet, "SLA met flag", "true/false or yes/no from the tool (a 'breached' column is inverted)", false, FieldKind.Flag),
    ];

    public static FieldInfo Info(TicketField field) => All.First(f => f.Field == field);
}
