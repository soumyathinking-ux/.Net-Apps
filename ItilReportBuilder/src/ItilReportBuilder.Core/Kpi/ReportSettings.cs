using ItilReportBuilder.Core.Models;

namespace ItilReportBuilder.Core.Kpi;

/// <summary>Response and resolution targets for one priority.</summary>
public sealed class SlaTarget
{
    public Priority Priority { get; set; }

    /// <summary>Response target, in hours of the SLA clock (working hours unless 24x7).</summary>
    public double ResponseHours { get; set; }

    /// <summary>Resolution target, in hours of the SLA clock (working hours unless 24x7).</summary>
    public double ResolutionHours { get; set; }

    /// <summary>True: the clock runs all day, every day. False: only in business hours.</summary>
    public bool TwentyFourSeven { get; set; }

    public SlaTarget Clone() => (SlaTarget)MemberwiseClone();
}

/// <summary>When the SLA clock runs for priorities that aren't 24x7.</summary>
public sealed class BusinessHours
{
    public TimeOnly Start { get; set; } = new(9, 0);
    public TimeOnly End { get; set; } = new(17, 0);
    public HashSet<DayOfWeek> WorkingDays { get; set; } =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];
    public HashSet<DateOnly> Holidays { get; set; } = [];

    public double HoursPerDay => Math.Max(0, (End - Start).TotalHours);

    public BusinessHours Clone() => new()
    {
        Start = Start,
        End = End,
        WorkingDays = [.. WorkingDays],
        Holidays = [.. Holidays],
    };
}

public enum SlaSource
{
    /// <summary>Work out met/breached from the timestamps and the targets.</summary>
    Calculated,
    /// <summary>Use the SLA flag column from the export where a row has one.</summary>
    FromFile,
}

public enum TrendGranularity { Auto, Day, Week, Month }

/// <summary>Everything the user can set before building a report.</summary>
public sealed class ReportSettings
{
    public string Title { get; set; } = "Incident Management KPI Report";
    public string Organisation { get; set; } = "";

    /// <summary>First day of the reporting period. Null: earliest opened date in the data.</summary>
    public DateOnly? From { get; set; }

    /// <summary>Last day of the reporting period (inclusive). Null: latest date in the data.</summary>
    public DateOnly? To { get; set; }

    public List<SlaTarget> SlaTargets { get; set; } = DefaultTargets();
    public BusinessHours BusinessHours { get; set; } = new();
    public SlaSource SlaSource { get; set; } = SlaSource.Calculated;

    /// <summary>The SLA percentage the service is held to (drives red/amber/green).</summary>
    public double SlaTargetPercent { get; set; } = 90;

    public TrendGranularity Granularity { get; set; } = TrendGranularity.Auto;

    /// <summary>How many rows charts show before folding the rest into "Other".</summary>
    public int TopN { get; set; } = 8;

    public SlaTarget? TargetFor(Priority p) => SlaTargets.FirstOrDefault(t => t.Priority == p);

    /// <summary>A common ITIL-style starting point; every service desk tunes these.</summary>
    public static List<SlaTarget> DefaultTargets() =>
    [
        new() { Priority = Priority.P1, ResponseHours = 0.25, ResolutionHours = 4, TwentyFourSeven = true },
        new() { Priority = Priority.P2, ResponseHours = 0.5, ResolutionHours = 8, TwentyFourSeven = true },
        new() { Priority = Priority.P3, ResponseHours = 2, ResolutionHours = 24, TwentyFourSeven = false },
        new() { Priority = Priority.P4, ResponseHours = 8, ResolutionHours = 40, TwentyFourSeven = false },
        new() { Priority = Priority.P5, ResponseHours = 16, ResolutionHours = 80, TwentyFourSeven = false },
    ];

    public ReportSettings Clone() => new()
    {
        Title = Title,
        Organisation = Organisation,
        From = From,
        To = To,
        SlaTargets = SlaTargets.Select(t => t.Clone()).ToList(),
        BusinessHours = BusinessHours.Clone(),
        SlaSource = SlaSource,
        SlaTargetPercent = SlaTargetPercent,
        Granularity = Granularity,
        TopN = TopN,
    };
}
