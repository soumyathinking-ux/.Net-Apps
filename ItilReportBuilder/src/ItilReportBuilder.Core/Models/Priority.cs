namespace ItilReportBuilder.Core.Models;

/// <summary>ITIL priority, normalised from whatever the source tool calls it.</summary>
public enum Priority
{
    Unknown = 0,
    P1 = 1,
    P2 = 2,
    P3 = 3,
    P4 = 4,
    P5 = 5,
}

public static class PriorityExtensions
{
    public static string Label(this Priority p) => p switch
    {
        Priority.P1 => "P1 - Critical",
        Priority.P2 => "P2 - High",
        Priority.P3 => "P3 - Moderate",
        Priority.P4 => "P4 - Low",
        Priority.P5 => "P5 - Planning",
        _ => "Unknown",
    };

    public static string Short(this Priority p) => p == Priority.Unknown ? "Unknown" : p.ToString();
}
