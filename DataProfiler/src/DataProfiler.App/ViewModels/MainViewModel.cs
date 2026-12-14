using System.Collections.ObjectModel;
using System.Data;
using System.IO;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DataProfiler.App.Charts;
using DataProfiler.App.Services;
using DataProfiler.Core.Export;
using DataProfiler.Core.Import;
using DataProfiler.Core.Insights;
using DataProfiler.Core.Profiling;
using DataProfiler.Core.Samples;
using DataProfiler.Core.Values;
using Wpf.Ui.Controls;

namespace DataProfiler.App.ViewModels;

/// <summary>
/// The whole app's state: the loaded file, its profile, and everything each page shows.
/// Profiling runs on a background thread; results are turned into screen-ready items here.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private string? _currentPath;
    private bool _quietSheetChange;

    public MainViewModel(AppSettings settings)
    {
        _settings = settings;
        _themeChoice = settings.Theme;
        _maxRows = settings.MaxRows;
        _selectedPage = Pages[0];
        ThemeService.Changed += (_, _) => RebuildVisuals();
    }

    public IReadOnlyList<PageItem> Pages { get; } =
    [
        new(PageKey.Home, "Home", SymbolRegular.Home24, false),
        new(PageKey.Overview, "Overview", SymbolRegular.Board24, true),
        new(PageKey.Findings, "Findings", SymbolRegular.Lightbulb24, true),
        new(PageKey.Columns, "Columns", SymbolRegular.ColumnTriple24, true),
        new(PageKey.Relationships, "Relationships", SymbolRegular.Branch24, true),
        new(PageKey.Trends, "Trends", SymbolRegular.DataTrending24, true),
        new(PageKey.Data, "Data", SymbolRegular.Table24, true),
        new(PageKey.Settings, "Settings", SymbolRegular.Settings24, false),
    ];

    public IReadOnlyList<SampleItem> Samples { get; } = SampleFiles.All.Select(s => new SampleItem(
        s.FileName, s.Title, s.Description, Path.GetExtension(s.FileName).TrimStart('.').ToUpperInvariant(),
        Path.GetExtension(s.FileName) switch
        {
            ".xlsx" => SymbolRegular.DocumentTable24,
            ".json" => SymbolRegular.DocumentData24,
            ".xml" => SymbolRegular.DocumentData24,
            ".parquet" => SymbolRegular.Database24,
            _ => SymbolRegular.Document24,
        })).ToList();

    public IReadOnlyList<string> Formats { get; } = ["CSV / TSV", "Excel", "JSON", "JSON Lines", "XML", "Parquet"];

    public IReadOnlyList<string> ThemeChoices { get; } = ["System", "Light", "Dark"];

    public IReadOnlyList<int> MaxRowChoices { get; } = [50_000, 250_000, 1_000_000];

    [ObservableProperty] private PageItem _selectedPage;
    [ObservableProperty] private DatasetProfile? _profile;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsIdle))] private bool _isBusy;
    [ObservableProperty] private string _busyText = "";
    [ObservableProperty] private string _statusText = "Open a file or try a sample to begin.";
    [ObservableProperty] private string _themeChoice;
    [ObservableProperty] private int _maxRows;

    public bool IsIdle => !IsBusy;
    public bool HasData => Profile is not null;

    // ---- Overview
    [ObservableProperty] private string _fileTitle = "";
    [ObservableProperty] private string _fileSubtitle = "";
    [ObservableProperty] private double _qualityScore;
    [ObservableProperty] private string _qualityGrade = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private IReadOnlyList<Kpi> _kpis = [];
    [ObservableProperty] private IReadOnlyList<QualityPart> _qualityParts = [];
    [ObservableProperty] private IReadOnlyList<InsightItem> _topInsights = [];
    [ObservableProperty] private IReadOnlyList<string> _loadNotes = [];
    [ObservableProperty] private IReadOnlyList<string> _sheets = [];
    [ObservableProperty] private string? _selectedSheet;
    public bool HasSheets => Sheets.Count > 1;

    // ---- Findings
    public IReadOnlyList<FilterChip> FilterKeys { get; } =
    [
        new("All", "All"), new("Critical", "Critical"), new("Warning", "Warnings"), new("Opportunity", "Business signals"),
        new("Info", "Notes"), new("Good", "Looks good"),
    ];
    [ObservableProperty] private string _severityFilter = "All";
    [ObservableProperty] private IReadOnlyList<InsightItem> _allInsights = [];
    [ObservableProperty] private IReadOnlyList<InsightItem> _filteredInsights = [];
    [ObservableProperty] private string _findingsCounts = "";

    // ---- Columns
    [ObservableProperty] private IReadOnlyList<ColumnItem> _columns = [];
    [ObservableProperty] private ColumnItem? _selectedColumn;
    [ObservableProperty] private IReadOnlyList<Fact> _columnFacts = [];
    [ObservableProperty] private ChartHolder? _columnChart;
    [ObservableProperty] private IReadOnlyList<InsightItem> _columnInsights = [];

    // ---- Relationships
    [ObservableProperty] private int _heatColumns;
    [ObservableProperty] private IReadOnlyList<HeatCell> _heatCells = [];
    [ObservableProperty] private IReadOnlyList<EffectItem> _correlationItems = [];
    [ObservableProperty] private IReadOnlyList<EffectItem> _effectItems = [];
    public bool HasHeatmap => HeatColumns > 2;

    // ---- Trends
    [ObservableProperty] private IReadOnlyList<TrendItem> _trends = [];
    [ObservableProperty] private TrendItem? _selectedTrend;
    [ObservableProperty] private ChartHolder? _trendChart;
    [ObservableProperty] private string _dropText = "";
    [ObservableProperty] private string _riseText = "";
    [ObservableProperty] private string _growthText = "";
    [ObservableProperty] private IReadOnlyList<DriverItem> _dropDrivers = [];
    [ObservableProperty] private IReadOnlyList<ChartIdea> _chartIdeas = [];
    public bool HasTrends => Trends.Count > 0;

    // ---- Data
    [ObservableProperty] private DataView? _previewTable;
    [ObservableProperty] private string _previewNote = "";
    public IReadOnlyList<string> PreviewHeaders { get; private set; } = [];

    public string AboutText { get; } =
        $"Data Profiler {typeof(MainViewModel).Assembly.GetName().Version?.ToString(3)} · © 2026 Soumyadeep Sarkar · All rights reserved.";

    partial void OnSelectedPageChanged(PageItem value)
    {
        if (value.NeedsData && !HasData) SelectedPage = Pages[0];
    }

    partial void OnSeverityFilterChanged(string value) =>
        FilteredInsights = value == "All" ? AllInsights : AllInsights.Where(i => i.Severity == value).ToList();

    partial void OnSelectedColumnChanged(ColumnItem? value) => BuildColumnDetail(value);

    partial void OnSelectedTrendChanged(TrendItem? value) => BuildTrendDetail(value);

    partial void OnSheetsChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasSheets));

    partial void OnSelectedSheetChanged(string? oldValue, string? newValue)
    {
        if (!_quietSheetChange && newValue is not null && _currentPath is not null && !IsBusy)
            _ = LoadFileAsync(_currentPath, newValue);
    }

    partial void OnThemeChoiceChanged(string value)
    {
        _settings.Theme = value;
        _settings.Save();
        ThemeService.Apply(value);
    }

    partial void OnMaxRowsChanged(int value)
    {
        _settings.MaxRows = value;
        _settings.Save();
    }

    partial void OnProfileChanged(DatasetProfile? value)
    {
        OnPropertyChanged(nameof(HasData));
        BuildAll();
    }

    [RelayCommand]
    private void Navigate(string key)
    {
        if (Enum.TryParse<PageKey>(key, out var k)) SelectedPage = Pages.First(p => p.Key == k);
    }

    [RelayCommand]
    private async Task OpenFile()
    {
        var path = DialogService.PickDataFile();
        if (path is not null) await LoadFileAsync(path);
    }

    [RelayCommand]
    private async Task LoadSample(SampleItem sample)
    {
        var folder = Path.Combine(Path.GetTempPath(), "DataProfiler", "samples");
        string path;
        try
        {
            path = await Task.Run(() => SampleFiles.Write(folder, sample.FileName));
        }
        catch (Exception ex)
        {
            DialogService.ShowError("The sample file couldn't be created: " + ex.Message);
            return;
        }
        await LoadFileAsync(path);
    }

    /// <summary>Loads and profiles a file, then shows the Overview. Safe to call from drag and drop.</summary>
    public async Task<bool> LoadFileAsync(string path, string? sheet = null)
    {
        if (IsBusy) return false;
        if (!FileLoader.IsSupported(path))
        {
            DialogService.ShowError($"\"{Path.GetFileName(path)}\" isn't a file type Data Profiler reads. Try CSV, Excel, JSON, XML or Parquet.");
            return false;
        }
        IsBusy = true;
        BusyText = $"Reading {Path.GetFileName(path)}…";
        var progress = new Progress<string>(s => BusyText = s);
        try
        {
            var options = new LoadOptions { MaxRows = MaxRows, SheetName = sheet };
            var (profile, sheets) = await Task.Run(() =>
            {
                var table = FileLoader.Load(path, options);
                var names = FileLoader.IsWorkbook(path) ? ExcelFileReader.SheetNames(path) : [];
                return (DatasetProfiler.Profile(table, progress: progress), names);
            });
            _currentPath = path;
            _quietSheetChange = true;
            Sheets = sheets;
            SelectedSheet = sheet ?? (sheets.Count > 0 ? ExtractSheet(profile.Source) ?? sheets[0] : null);
            _quietSheetChange = false;
            Profile = profile;
            StatusText = $"{profile.Source} · {NumberFormat.Count(profile.TotalRows)} rows · profiled in {profile.Elapsed.TotalSeconds:0.0}s";
            SelectedPage = Pages.First(p => p.Key == PageKey.Overview);
            return true;
        }
        catch (Exception ex)
        {
            DialogService.ShowError($"Data Profiler couldn't read \"{Path.GetFileName(path)}\".\n\n{ex.Message}");
            return false;
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
        }
    }

    private static string? ExtractSheet(string source)
    {
        var open = source.LastIndexOf('[');
        return open >= 0 && source.EndsWith(']') ? source[(open + 1)..^1] : null;
    }

    private string BaseName => Path.GetFileNameWithoutExtension(_currentPath ?? "profile") + "-profile";

    [RelayCommand]
    private void ExportHtml() => Export("Save the HTML report", ".html", "Web page (*.html)|*.html", HtmlReportExporter.Write, open: true);

    [RelayCommand]
    private void ExportExcel() => Export("Save the Excel report", ".xlsx", "Excel workbook (*.xlsx)|*.xlsx", ExcelReportExporter.Write, open: false);

    [RelayCommand]
    private void ExportJson() => Export("Save the JSON profile", ".json", "JSON (*.json)|*.json", JsonReportExporter.Write, open: false);

    private void Export(string title, string ext, string filter, Action<DatasetProfile, string> write, bool open)
    {
        if (Profile is null) return;
        var path = DialogService.PickSavePath(title, BaseName + ext, filter);
        if (path is null) return;
        try
        {
            write(Profile, path);
            StatusText = $"Saved {Path.GetFileName(path)}";
            if (open) DialogService.OpenInShell(path);
        }
        catch (Exception ex)
        {
            DialogService.ShowError($"The report couldn't be saved.\n\n{ex.Message}");
        }
    }

    [RelayCommand]
    private void ShowFindingsFor(string? severity)
    {
        SeverityFilter = string.IsNullOrEmpty(severity) ? "All" : severity;
        Navigate(nameof(PageKey.Findings));
    }

    // ------------------------------------------------------------------ building screen items

    private void BuildAll()
    {
        var p = Profile;
        if (p is null) return;

        FileTitle = p.Source;
        FileSubtitle = $"{p.Format} · {NumberFormat.Count(p.TotalRows)} rows × {p.ColumnCount} columns" +
                       (p.Domain == "general" ? "" : $" · looks like {p.Domain} data") +
                       (p.IsSampled ? $" · {NumberFormat.Count(p.Rows)} rows sampled" : "");
        QualityScore = p.Quality.Overall;
        QualityGrade = p.Quality.Grade;
        Summary = p.ExecutiveSummary;
        LoadNotes = p.LoadNotes;

        var critical = p.InsightCount(Severity.Critical);
        var warnings = p.InsightCount(Severity.Warning);
        Kpis =
        [
            new("Rows", NumberFormat.Count(p.TotalRows), p.IsSampled ? $"{NumberFormat.Count(p.Rows)} analysed" : "all analysed"),
            new("Columns", NumberFormat.Count(p.ColumnCount), $"{p.Columns.Count(c => c.IsMeasure)} measures · {p.Columns.Count(c => c.IsCategory)} categories"),
            new("Filled in", NumberFormat.Pct(p.CompletenessShare), "of all cells"),
            new("Duplicate rows", NumberFormat.Count(p.DuplicateRows), p.DuplicateRows == 0 ? "none found" : NumberFormat.Pct(p.DuplicateRows / (double)Math.Max(1, p.Rows)) + " of rows"),
            new("Issues", NumberFormat.Count(critical + warnings), $"{critical} critical · {warnings} warnings"),
        ];
        QualityParts =
        [
            new("Completeness", p.Quality.Completeness),
            new("Validity", p.Quality.Validity),
            new("Uniqueness", p.Quality.Uniqueness),
            new("Consistency", p.Quality.Consistency),
        ];

        AllInsights = p.Insights.Select(i => new InsightItem(i)).ToList();
        TopInsights = AllInsights.Where(i => i.Severity != nameof(Severity.Good)).Take(4).ToList();
        FindingsCounts = $"{critical} critical · {warnings} warnings · {p.InsightCount(Severity.Opportunity)} business signals · {p.InsightCount(Severity.Info)} notes · {p.InsightCount(Severity.Good)} looking good";
        SeverityFilter = "All";
        OnSeverityFilterChanged("All");

        Columns = p.Columns.Select(c => new ColumnItem(c)).ToList();
        SelectedColumn = Columns.FirstOrDefault(c => c.HasIssue) ?? Columns.FirstOrDefault();

        Trends = p.Trends.Select(t => new TrendItem(t)).ToList();
        OnPropertyChanged(nameof(HasTrends));
        SelectedTrend = Trends.FirstOrDefault();
        ChartIdeas = p.Charts.Select(c => new ChartIdea(c.Kind.ToString(), c.Title, c.Reason, c.Kind switch
        {
            ChartKind.Histogram => SymbolRegular.DataHistogram24,
            ChartKind.Bar => SymbolRegular.DataBarVertical24,
            ChartKind.Line => SymbolRegular.DataTrending24,
            ChartKind.Scatter => SymbolRegular.DataScatter24,
            ChartKind.Heatmap => SymbolRegular.BoardSplit24,
            _ => SymbolRegular.ChartMultiple24,
        })).ToList();

        BuildPreview(p);
        RebuildVisuals();
    }

    /// <summary>Charts and colour cells depend on the theme, so they are rebuilt when it changes.</summary>
    private void RebuildVisuals()
    {
        if (Profile is null) return;
        BuildColumnDetail(SelectedColumn);
        BuildTrendDetail(SelectedTrend);
        BuildRelationships(Profile);
    }

    private void BuildColumnDetail(ColumnItem? item)
    {
        if (item is null || Profile is null)
        {
            ColumnFacts = [];
            ColumnChart = null;
            ColumnInsights = [];
            return;
        }
        var c = item.Profile;
        string V(double v) => c.Role == ColumnRole.Percentage ? NumberFormat.Full(v, percent: true) : NumberFormat.Full(v, c.Currency);
        var facts = new List<Fact>
        {
            new("Type", c.TypeLabel),
            new("Filled in", $"{NumberFormat.Count(c.Present)} ({NumberFormat.Pct(1 - c.MissingShare)})"),
            new("Missing", NumberFormat.Count(c.Missing) + (c.Placeholders > 0 ? $" ({NumberFormat.Count(c.Placeholders)} written as text)" : "")),
            new("Distinct values", NumberFormat.Count(c.Distinct)),
        };
        if (c.Invalid > 0) facts.Add(new("Unreadable values", NumberFormat.Count(c.Invalid)));
        if (c.Numeric is { } n)
        {
            facts.Add(new("Minimum", V(n.Min)));
            facts.Add(new("Median", V(n.Median)));
            facts.Add(new("Average", V(n.Mean)));
            facts.Add(new("Maximum", V(n.Max)));
            if (c.IsMeasure) facts.Add(new("Total", V(n.Sum)));
            facts.Add(new("Outliers", NumberFormat.Count(n.Outliers)));
        }
        if (c.Dates is { } d)
        {
            facts.Add(new("From", d.CoreMin.ToString("dd MMM yyyy")));
            facts.Add(new("To", d.CoreMax.ToString("dd MMM yyyy")));
            facts.Add(new("Read as", d.OrderUsed switch
            {
                DateOrder.DayFirst => "Day first (dd/mm)",
                DateOrder.MonthFirst => "Month first (mm/dd)",
                _ => "Unambiguous dates",
            }));
            facts.Add(new("Weekend share", NumberFormat.Pct(d.WeekendShare)));
        }
        if (c.Text is { } t)
        {
            facts.Add(new("Length", $"{t.MinLength}–{t.MaxLength} characters"));
            if (t.Variants.Count > 0) facts.Add(new("Spelling variants", $"{t.Variants.Count} groups, {NumberFormat.Count(t.VariantRows)} rows"));
        }
        ColumnFacts = facts;

        var dark = ThemeService.IsDark;
        ColumnChart = c switch
        {
            { Numeric.Histogram.Count: > 0 } when c.Role is not ColumnRole.Identifier and not ColumnRole.Flag =>
                new ChartHolder("Distribution", ChartFactory.Histogram(c, dark)),
            { Dates.ByMonth.Count: > 1 } => new ChartHolder("Rows per month", ChartFactory.Months(c.Dates.ByMonth, dark)),
            { TopValues.Count: > 0 } when c.Role is not ColumnRole.Identifier and not ColumnRole.FreeText and not ColumnRole.Email and not ColumnRole.Phone && c.UniqueShare < 0.9 =>
                new ChartHolder("Most common values",
                ChartFactory.TopValues(c.TopValues.Take(10).Select(v => (v.Value, (double)v.Count)).ToList(), dark)),
            _ => null,
        };
        ColumnInsights = AllInsights.Where(i => i.ColumnNames.Contains(c.Name)).ToList();
    }

    private void BuildTrendDetail(TrendItem? item)
    {
        if (item is null)
        {
            TrendChart = null;
            DropText = RiseText = GrowthText = "";
            DropDrivers = [];
            return;
        }
        var t = item.Series;
        TrendChart = new ChartHolder(item.Title, ChartFactory.Trend(t, ThemeService.IsDark));
        string F(double v) => t.IsPercent ? NumberFormat.Short(v, percent: true) : t.Measure is null ? NumberFormat.Count((long)Math.Round(v)) : NumberFormat.Short(v, t.Currency);
        DropText = t.BiggestDrop is { } d
            ? $"Biggest fall: {d.Month:MMMM yyyy}, down {NumberFormat.Pct(-d.ChangeShare, 0)} ({F(d.Before)} → {F(d.After)})."
            : "No month fell by 10% or more.";
        RiseText = t.BiggestRise is { } r
            ? $"Biggest rise: {r.Month:MMMM yyyy}, up {NumberFormat.Pct(r.ChangeShare, 0)} ({F(r.Before)} → {F(r.After)})."
            : "No month rose by 10% or more.";
        GrowthText = Math.Abs(t.MonthlyGrowth) < 0.005
            ? "Broadly flat over the period."
            : $"{(t.MonthlyGrowth > 0 ? "Growing" : "Shrinking")} about {NumberFormat.Pct(Math.Abs(t.MonthlyGrowth))} a month on a straight-line fit." +
              (t.LastMonthPartial ? " The last month is only partly in the file (dashed)." : "");
        DropDrivers = t.BiggestDrop?.Drivers.Select(x => new DriverItem($"{x.Category} = {x.Group}", $"{F(x.Before)} → {F(x.After)}", x.ShareOfChange)).ToList() ?? [];
    }

    private void BuildRelationships(DatasetProfile p)
    {
        // Heatmap of the measures that take part in the strongest relationships (8 at most, so labels fit).
        var names = p.Correlations.OrderByDescending(c => Math.Abs(c.R))
            .SelectMany(c => new[] { c.ColumnA, c.ColumnB }).Distinct().Take(8).ToList();
        var cells = new List<HeatCell>();
        var text = Brush("TextPrimary", Colors.Black);
        var muted = Brush("TextSecondary", Colors.Gray);
        if (names.Count >= 2)
        {
            cells.Add(new HeatCell("", "", Brushes.Transparent, text, true));
            foreach (var n in names) cells.Add(new HeatCell(Short(n), n, Brushes.Transparent, muted, true));
            foreach (var a in names)
            {
                cells.Add(new HeatCell(Short(a), a, Brushes.Transparent, muted, true));
                foreach (var b in names)
                {
                    var r = a == b ? 1 : p.Correlations.FirstOrDefault(c => (c.ColumnA == a && c.ColumnB == b) || (c.ColumnA == b && c.ColumnB == a))?.R ?? 0;
                    var baseColor = r >= 0 ? Color.FromRgb(0x00, 0x78, 0xD4) : Color.FromRgb(0xD8, 0x3B, 0x01);
                    var alpha = (byte)Math.Round(25 + Math.Abs(r) * 210);
                    var fill = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
                    fill.Freeze();
                    cells.Add(new HeatCell(r.ToString("0.00"), $"{a} and {b}: r = {r:0.00}", fill, Math.Abs(r) > 0.55 ? Brushes.White : text, false));
                }
            }
        }
        HeatColumns = names.Count >= 2 ? names.Count + 1 : 0;
        HeatCells = cells;
        OnPropertyChanged(nameof(HasHeatmap));

        CorrelationItems = p.Correlations.Where(c => Math.Abs(c.R) >= 0.3).OrderByDescending(c => Math.Abs(c.R)).Take(8)
            .Select(c => new EffectItem($"{c.ColumnA}  ↔  {c.ColumnB}",
                $"{char.ToUpper(c.Strength[0]) + c.Strength[1..]} {(c.R > 0 ? "positive" : "negative")} relationship, r = {c.R:0.00} across {NumberFormat.Count(c.Pairs)} rows",
                Math.Abs(c.R))).ToList();

        EffectItems = p.CategoryEffects.Take(8).Select(e =>
        {
            var m = p.Column(e.Measure);
            string V(double v) => m?.Role == ColumnRole.Percentage ? NumberFormat.Short(v, percent: true) : NumberFormat.Short(v, m?.Currency);
            return new EffectItem($"{e.Category} explains {e.Measure}",
                $"\"{e.HighestGroup}\" averages {V(e.HighestMean)}, \"{e.LowestGroup}\" {V(e.LowestMean)} · {e.Groups} groups", e.EtaSquared);
        }).ToList();
    }

    private static string Short(string name) => name.Length > 14 ? name[..13] + "…" : name;

    private static Brush Brush(string key, Color fallback) =>
        Application.Current?.TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);

    private void BuildPreview(DatasetProfile p)
    {
        var table = new DataTable();
        PreviewHeaders = p.Headers;
        for (var i = 0; i < p.Headers.Count; i++) table.Columns.Add("c" + i, typeof(string));
        foreach (var row in p.PreviewRows)
        {
            var values = new object[p.Headers.Count];
            for (var i = 0; i < values.Length; i++) values[i] = i < row.Length ? ValueParser.Text(row[i]) : "";
            table.Rows.Add(values);
        }
        PreviewTable = table.DefaultView;
        PreviewNote = $"The first {NumberFormat.Count(p.PreviewRows.Count)} rows as they were read, after the header was found and merged cells were filled.";
    }
}
