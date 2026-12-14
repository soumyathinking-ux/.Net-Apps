using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ItilReportBuilder.Core.Import;
using ItilReportBuilder.Core.Mapping;
using ItilReportBuilder.Core.Models;
using ItilReportBuilder.Core.Parsing;

namespace ItilReportBuilder.App.ViewModels;

public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One ITIL field and the column of the file it is read from.</summary>
public sealed partial class FieldMappingRow : ObservableObject
{
    public const string NotMapped = "(not mapped)";
    private readonly RawTable _table;

    public FieldMappingRow(FieldInfo info, RawTable table, IReadOnlyList<string> options, string? column, double confidence)
    {
        Info = info;
        _table = table;
        Options = options;
        _selectedColumn = column ?? NotMapped;
        AutoConfidence = column is null ? 0 : confidence;
        AutoColumn = column;
        UpdateSamples();
    }

    public FieldInfo Info { get; }
    public string Name => Info.DisplayName + (Info.Required ? " *" : "");
    public string Description => Info.Description;
    public IReadOnlyList<string> Options { get; }
    public string? AutoColumn { get; }
    public double AutoConfidence { get; }

    [ObservableProperty]
    private string _selectedColumn;

    [ObservableProperty]
    private string _samples = "";

    public string? Column => SelectedColumn == NotMapped ? null : SelectedColumn;
    public bool IsMapped => Column is not null;
    public bool IsMissingRequired => Info.Required && !IsMapped;

    /// <summary>How the column was chosen, shown beside the drop-down.</summary>
    public string Match => Column is null
        ? (Info.Required ? "Required" : "Not used")
        : Column == AutoColumn
            ? AutoConfidence >= 0.85 ? "Auto: strong match" : "Auto: likely match"
            : "Chosen by you";

    partial void OnSelectedColumnChanged(string value)
    {
        UpdateSamples();
        OnPropertyChanged(nameof(Column));
        OnPropertyChanged(nameof(IsMapped));
        OnPropertyChanged(nameof(IsMissingRequired));
        OnPropertyChanged(nameof(Match));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Changed;

    private void UpdateSamples()
    {
        if (Column is null) { Samples = ""; return; }
        int idx = ColumnAutoMapper.IndexOf(_table, Column);
        if (idx < 0) { Samples = ""; return; }
        var values = _table.Sample(idx, 60)
            .Select(v => v is DateTime d ? d.ToString("yyyy-MM-dd HH:mm") : Convert.ToString(v) ?? "")
            .Where(s => s.Length > 0)
            .Distinct()
            .Take(3)
            .Select(s => s.Length > 28 ? s[..27] + "…" : s);
        Samples = string.Join("   ·   ", values);
    }
}

/// <summary>Step 2: review the automatic column mapping and fix anything it got wrong.</summary>
public sealed partial class MappingViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public MappingViewModel(MainViewModel main) => _main = main;

    public ObservableCollection<FieldMappingRow> Rows { get; } = [];

    public IReadOnlyList<Choice<DateOrder>> DateOrders { get; } =
    [
        new(DateOrder.Auto, "Work it out from the file"),
        new(DateOrder.DayFirst, "Day first (31/12/2026)"),
        new(DateOrder.MonthFirst, "Month first (12/31/2026)"),
    ];

    [ObservableProperty]
    private Choice<DateOrder>? _selectedDateOrder;

    [ObservableProperty]
    private string _dateOrderNote = "";

    [ObservableProperty]
    private bool _slaColumnIsBreachFlag;

    [ObservableProperty]
    private string _sourceName = "";

    [ObservableProperty]
    private string _problem = "";

    [ObservableProperty]
    private string _mappedSummary = "";

    public bool CanContinue => Rows.Count > 0 && Rows.All(r => !r.IsMissingRequired);

    public void Load(RawTable table, AutoMapResult auto)
    {
        foreach (var r in Rows) r.Changed -= OnRowChanged;
        Rows.Clear();
        SourceName = table.SourceName;
        var options = new List<string> { FieldMappingRow.NotMapped };
        options.AddRange(table.Headers);
        foreach (var info in TicketFields.All)
        {
            var suggestion = auto.Suggestions.FirstOrDefault(s => s.Field == info.Field);
            var row = new FieldMappingRow(info, table, options, auto.Mapping[info.Field], suggestion?.Confidence ?? 0);
            row.Changed += OnRowChanged;
            Rows.Add(row);
        }

        SelectedDateOrder = DateOrders[0];
        SlaColumnIsBreachFlag = auto.Mapping.SlaColumnIsBreachFlag;
        var detected = auto.DateOrder;
        DateOrderNote = !detected.HasNumericDates
            ? "Dates in this file don't need a day/month order."
            : detected.Ambiguous
                ? $"Every date could be read either way, so I'll assume {(detected.Order == DateOrder.DayFirst ? "day first" : "month first")}. Change it if that's wrong."
                : $"Detected {(detected.Order == DateOrder.DayFirst ? "day first" : "month first")} from the dates in the file.";
        Refresh();
    }

    private void OnRowChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        var missing = Rows.Where(r => r.IsMissingRequired).Select(r => r.Info.DisplayName).ToList();
        var duplicates = Rows.Where(r => r.IsMapped).GroupBy(r => r.Column).Where(g => g.Count() > 1)
            .Select(g => $"\"{g.Key}\"").ToList();
        Problem = missing.Count > 0
            ? "Choose a column for " + string.Join(", ", missing) + " to carry on."
            : duplicates.Count > 0
                ? "Heads up: " + string.Join(", ", duplicates) + " is used for more than one field."
                : "";
        MappedSummary = $"{Rows.Count(r => r.IsMapped)} of {Rows.Count} fields mapped.";
        OnPropertyChanged(nameof(CanContinue));
        OnPropertyChanged(nameof(HasSlaColumn));
        ContinueCommand.NotifyCanExecuteChanged();
    }

    public bool HasSlaColumn => Rows.Any(r => r.Info.Field == TicketField.SlaMet && r.IsMapped);

    public ColumnMapping BuildMapping()
    {
        var mapping = new ColumnMapping
        {
            DateOrder = SelectedDateOrder?.Value ?? DateOrder.Auto,
            SlaColumnIsBreachFlag = SlaColumnIsBreachFlag,
        };
        foreach (var r in Rows) mapping[r.Info.Field] = r.Column;
        return mapping;
    }

    [RelayCommand]
    private void ResetToAuto()
    {
        foreach (var r in Rows) r.SelectedColumn = r.AutoColumn ?? FieldMappingRow.NotMapped;
    }

    [RelayCommand(CanExecute = nameof(CanContinue))]
    private void Continue() => _main.OnMappingConfirmed(BuildMapping());
}
