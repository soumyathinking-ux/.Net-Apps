using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ItilReportBuilder.App.Services;
using ItilReportBuilder.Core.Import;
using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Mapping;
using ItilReportBuilder.Core.Parsing;

namespace ItilReportBuilder.App.ViewModels;

public enum Step { Import, Mapping, Settings, Dashboard }

public sealed partial class StepItem : ObservableObject
{
    public StepItem(Step step, int number, string title, string subtitle)
    {
        Step = step;
        Number = number;
        Title = title;
        Subtitle = subtitle;
    }

    public Step Step { get; }
    public int Number { get; }
    public string Title { get; }
    public string Subtitle { get; }

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    private bool _isDone;
}

/// <summary>
/// Holds the shared state of one session (the loaded table, the column mapping, the settings and the
/// calculated report) and moves the user through the four steps.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;

    public MainViewModel() : this(new DialogService()) { }

    public MainViewModel(IDialogService dialogs)
    {
        _dialogs = dialogs;
        Settings = SettingsStore.Load();
        Steps =
        [
            new StepItem(Step.Import, 1, "Import", "Load a CSV or Excel export"),
            new StepItem(Step.Mapping, 2, "Map columns", "Match your headings to ITIL fields"),
            new StepItem(Step.Settings, 3, "Settings", "Period, SLA targets, hours"),
            new StepItem(Step.Dashboard, 4, "Dashboard", "KPIs, charts and export"),
        ];
        Steps[0].IsEnabled = true;
        ImportPage = new ImportViewModel(this, dialogs);
        MappingPage = new MappingViewModel(this);
        SettingsPage = new SettingsViewModel(this);
        DashboardPage = new DashboardViewModel(this, dialogs);
        _selectedStep = Steps[0];
        _currentPage = ImportPage;
    }

    public ObservableCollection<StepItem> Steps { get; }
    public ImportViewModel ImportPage { get; }
    public MappingViewModel MappingPage { get; }
    public SettingsViewModel SettingsPage { get; }
    public DashboardViewModel DashboardPage { get; }

    public string AppVersion { get; } =
        "Version " + (typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");

    // ---- shared session state ----
    public RawTable? Table { get; private set; }
    public ColumnMapping? Mapping { get; set; }
    public ReportSettings Settings { get; private set; }
    public ImportResult? Import { get; private set; }
    public KpiReport? Report { get; private set; }

    [ObservableProperty]
    private StepItem _selectedStep;

    [ObservableProperty]
    private object _currentPage;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _busyText = "";

    [ObservableProperty]
    private string _statusText = "Load an incident export to begin. Your data stays on this computer.";

    partial void OnSelectedStepChanged(StepItem value)
    {
        if (value is null) return;
        if (!value.IsEnabled)
        {
            // Keep the list selection in step with the page actually shown.
            SelectedStep = Steps.First(s => ReferenceEquals(PageFor(s.Step), CurrentPage));
            return;
        }
        if (value.Step == Step.Dashboard && !ReferenceEquals(CurrentPage, DashboardPage)) DashboardPage.BuildCharts();
        CurrentPage = PageFor(value.Step);
    }

    private object PageFor(Step step) => step switch
    {
        Step.Import => ImportPage,
        Step.Mapping => MappingPage,
        Step.Settings => SettingsPage,
        _ => DashboardPage,
    };

    public void GoTo(Step step)
    {
        var item = Steps[(int)step];
        item.IsEnabled = true;
        SelectedStep = item;
    }

    /// <summary>Called by the import page once a table has been read.</summary>
    public void OnTableLoaded(RawTable table)
    {
        Table = table;
        Import = null;
        Report = null;
        foreach (var s in Steps.Skip(1)) { s.IsEnabled = false; s.IsDone = false; }
        Steps[0].IsDone = true;
        var auto = ColumnAutoMapper.Map(table);
        Mapping = auto.Mapping;
        MappingPage.Load(table, auto);
        Steps[1].IsEnabled = true;
        StatusText = $"Loaded {table.RowCount:#,0} rows from {table.SourceName}. Check the preview, then map the columns.";
    }

    /// <summary>Called by the mapping page when the user confirms the mapping.</summary>
    public void OnMappingConfirmed(ColumnMapping mapping)
    {
        Mapping = mapping;
        Steps[1].IsDone = true;
        // A changed mapping means the old report is out of date until it's rebuilt.
        Steps[2].IsDone = false;
        Steps[3].IsEnabled = false;
        Steps[3].IsDone = false;
        SettingsPage.Load(Settings, mapping);
        GoTo(Step.Settings);
    }

    /// <summary>Normalises the table with the current mapping, calculates the KPIs and opens the dashboard.</summary>
    [RelayCommand]
    public async Task BuildReportAsync()
    {
        if (Table is null || Mapping is null) return;
        var settings = SettingsPage.ToSettings();
        var table = Table;
        var mapping = Mapping.Clone();
        try
        {
            IsBusy = true;
            BusyText = "Calculating KPIs…";
            var (import, report) = await Task.Run(() =>
            {
                var imp = TicketNormalizer.Normalize(table, mapping);
                var rep = new KpiCalculator(settings).Calculate(imp, table.SourceName);
                return (imp, rep);
            });
            Settings = settings;
            SettingsStore.Save(settings);
            Import = import;
            Report = report;
            Steps[2].IsDone = true;
            Steps[3].IsDone = true;
            DashboardPage.Load(report, import);
            StatusText = $"{report.Summary.Opened:#,0} tickets opened between {report.PeriodLabel}. " +
                         $"{import.Quality.ImportedRows:#,0} of {import.Quality.SourceRows:#,0} rows used." +
                         (SettingsPage.Validation.Length > 0 ? " " + SettingsPage.Validation : "");
            GoTo(Step.Dashboard);
        }
        catch (Exception ex)
        {
            _dialogs.Error("The report couldn't be built.\n\n" + ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RunBusyAsync(string text, Func<Task> work)
    {
        try
        {
            IsBusy = true;
            BusyText = text;
            await work();
        }
        finally
        {
            IsBusy = false;
        }
    }
}
