using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Mapping;
using ItilReportBuilder.Core.Models;

namespace ItilReportBuilder.App.ViewModels;

/// <summary>An editable SLA target row for one priority.</summary>
public sealed partial class SlaTargetRow : ObservableObject
{
    public SlaTargetRow(SlaTarget t)
    {
        Priority = t.Priority;
        _responseHours = t.ResponseHours;
        _resolutionHours = t.ResolutionHours;
        _twentyFourSeven = t.TwentyFourSeven;
    }

    public Priority Priority { get; }
    public string Label => Priority.Label();

    [ObservableProperty]
    private double _responseHours;

    [ObservableProperty]
    private double _resolutionHours;

    [ObservableProperty]
    private bool _twentyFourSeven;

    public SlaTarget ToTarget() => new()
    {
        Priority = Priority,
        ResponseHours = Math.Max(0, ResponseHours),
        ResolutionHours = Math.Max(0, ResolutionHours),
        TwentyFourSeven = TwentyFourSeven,
    };
}

public sealed partial class WorkingDay : ObservableObject
{
    public WorkingDay(DayOfWeek day, bool on)
    {
        Day = day;
        _isOn = on;
    }

    public DayOfWeek Day { get; }
    public string Label => CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(Day);

    [ObservableProperty]
    private bool _isOn;
}

/// <summary>Step 3: report title, period, SLA targets and business hours.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public SettingsViewModel(MainViewModel main) => _main = main;

    public ObservableCollection<SlaTargetRow> Targets { get; } = [];
    public ObservableCollection<WorkingDay> WorkingDays { get; } = [];

    public IReadOnlyList<Choice<TrendGranularity>> Granularities { get; } =
    [
        new(TrendGranularity.Auto, "Automatic (by period length)"),
        new(TrendGranularity.Day, "Daily"),
        new(TrendGranularity.Week, "Weekly"),
        new(TrendGranularity.Month, "Monthly"),
    ];

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _organisation = "";
    [ObservableProperty] private DateTime? _from;
    [ObservableProperty] private DateTime? _to;
    [ObservableProperty] private string _businessStart = "09:00";
    [ObservableProperty] private string _businessEnd = "17:00";
    [ObservableProperty] private string _holidays = "";
    [ObservableProperty] private double _slaTargetPercent = 90;
    [ObservableProperty] private bool _useFileSla;
    [ObservableProperty] private bool _fileSlaAvailable;
    [ObservableProperty] private Choice<TrendGranularity>? _selectedGranularity;
    [ObservableProperty] private int _topN = 8;
    [ObservableProperty] private string _validation = "";

    public void Load(ReportSettings s, ColumnMapping mapping)
    {
        Title = s.Title;
        Organisation = s.Organisation;
        From = s.From?.ToDateTime(TimeOnly.MinValue);
        To = s.To?.ToDateTime(TimeOnly.MinValue);
        Targets.Clear();
        foreach (var p in new[] { Priority.P1, Priority.P2, Priority.P3, Priority.P4, Priority.P5 })
            Targets.Add(new SlaTargetRow(s.TargetFor(p) ?? ReportSettings.DefaultTargets().First(t => t.Priority == p)));
        WorkingDays.Clear();
        foreach (var d in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
                     DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
            WorkingDays.Add(new WorkingDay(d, s.BusinessHours.WorkingDays.Contains(d)));
        BusinessStart = s.BusinessHours.Start.ToString("HH:mm", CultureInfo.InvariantCulture);
        BusinessEnd = s.BusinessHours.End.ToString("HH:mm", CultureInfo.InvariantCulture);
        Holidays = string.Join(", ", s.BusinessHours.Holidays.Order().Select(h => h.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        SlaTargetPercent = s.SlaTargetPercent;
        FileSlaAvailable = mapping.IsMapped(TicketField.SlaMet);
        UseFileSla = FileSlaAvailable && s.SlaSource == SlaSource.FromFile;
        SelectedGranularity = Granularities.FirstOrDefault(g => g.Value == s.Granularity) ?? Granularities[0];
        TopN = s.TopN;
        Validation = "";
    }

    /// <summary>Builds settings from the form. Invalid entries fall back to safe values and are reported.</summary>
    public ReportSettings ToSettings()
    {
        var problems = new List<string>();
        var bh = new BusinessHours();
        if (TimeOnly.TryParse(BusinessStart, CultureInfo.InvariantCulture, out var start)) bh.Start = start;
        else problems.Add("business hours start");
        if (TimeOnly.TryParse(BusinessEnd, CultureInfo.InvariantCulture, out var end)) bh.End = end;
        else problems.Add("business hours end");
        if (bh.End <= bh.Start) { bh.Start = new(9, 0); bh.End = new(17, 0); problems.Add("business hours (end before start)"); }
        bh.WorkingDays = [.. WorkingDays.Where(d => d.IsOn).Select(d => d.Day)];
        if (bh.WorkingDays.Count == 0)
        {
            bh.WorkingDays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];
            problems.Add("working days (none ticked)");
        }
        foreach (var part in Holidays.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (DateOnly.TryParseExact(part, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var h)) bh.Holidays.Add(h);
            else problems.Add($"holiday \"{part}\"");
        }

        DateOnly? from = From.HasValue ? DateOnly.FromDateTime(From.Value) : null;
        DateOnly? to = To.HasValue ? DateOnly.FromDateTime(To.Value) : null;
        if (from.HasValue && to.HasValue && to < from)
        {
            (from, to) = (to, from);
            problems.Add("period (dates swapped)");
        }

        Validation = problems.Count == 0 ? "" : "I adjusted: " + string.Join(", ", problems) + ".";

        return new ReportSettings
        {
            Title = string.IsNullOrWhiteSpace(Title) ? "Incident Management KPI Report" : Title.Trim(),
            Organisation = Organisation.Trim(),
            From = from,
            To = to,
            SlaTargets = Targets.Select(t => t.ToTarget()).ToList(),
            BusinessHours = bh,
            SlaSource = UseFileSla && FileSlaAvailable ? SlaSource.FromFile : SlaSource.Calculated,
            SlaTargetPercent = Math.Clamp(SlaTargetPercent, 1, 100),
            Granularity = SelectedGranularity?.Value ?? TrendGranularity.Auto,
            TopN = Math.Clamp(TopN, 3, 20),
        };
    }

    [RelayCommand]
    private void ClearPeriod()
    {
        From = null;
        To = null;
    }

    [RelayCommand]
    private void ResetTargets()
    {
        Targets.Clear();
        foreach (var t in ReportSettings.DefaultTargets()) Targets.Add(new SlaTargetRow(t));
        SlaTargetPercent = 90;
    }

    [RelayCommand]
    private Task BuildAsync() => _main.BuildReportAsync();
}
