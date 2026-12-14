using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ItilReportBuilder.App.Charts;
using ItilReportBuilder.App.Services;
using ItilReportBuilder.Core.Export;
using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Models;
using ItilReportBuilder.Core.Parsing;
using OxyPlot;

namespace ItilReportBuilder.App.ViewModels;

/// <summary>A KPI tile with its status shown as colour, icon and words (never colour alone).</summary>
public sealed class TileViewModel
{
    private static readonly Brush Good = Frozen("#0AAC23");
    private static readonly Brush Warn = Frozen("#E09B00");
    private static readonly Brush Bad = Frozen("#DC3C3D");
    private static readonly Brush None = Frozen("#C9CED6");

    public TileViewModel(KpiTile tile)
    {
        Name = tile.Name;
        Value = tile.Value;
        Detail = tile.Detail;
        Definition = tile.Definition;
        HasStatus = tile.Rag != Rag.None;
        StatusText = HasStatus ? ReportText.RagLabel(tile.Rag) : "";
        StatusIcon = tile.Rag switch { Rag.Green => "✔", Rag.Amber => "▲", Rag.Red => "✖", _ => "" };
        StatusBrush = tile.Rag switch { Rag.Green => Good, Rag.Amber => Warn, Rag.Red => Bad, _ => None };
    }

    public string Name { get; }
    public string Value { get; }
    public string Detail { get; }
    public string Definition { get; }
    public bool HasStatus { get; }
    public string StatusText { get; }
    public string StatusIcon { get; }
    public Brush StatusBrush { get; }

    private static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

public sealed record BreakdownRowViewModel(string Name, int Opened, int Resolved, int Backlog, string Share,
    string Mttr, string ResolutionSla, string ResponseSla);

public sealed record BreakdownViewModel(string Dimension, IReadOnlyList<BreakdownRowViewModel> Rows);

public sealed record PrioritySlaViewModel(string Priority, string ResponseTarget, string ResolutionTarget, int Opened,
    int Resolved, string ResponseSla, string ResolutionSla, string Mttr, int OpenPastTarget);

public sealed record QualityIssueViewModel(string Severity, string Message, int Count, string Rows);

public sealed record ChartViewModel(string Title, string Caption, PlotModel Model);

/// <summary>Step 4: KPI tiles, charts, breakdowns, data quality and exports.</summary>
public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly IDialogService _dialogs;
    private KpiReport? _report;
    private ImportResult? _import;

    public DashboardViewModel(MainViewModel main, IDialogService dialogs)
    {
        _main = main;
        _dialogs = dialogs;
    }

    public ObservableCollection<TileViewModel> Tiles { get; } = [];
    public ObservableCollection<string> Highlights { get; } = [];
    public ObservableCollection<ChartViewModel> Charts { get; } = [];
    public ObservableCollection<BreakdownViewModel> Breakdowns { get; } = [];
    public ObservableCollection<PrioritySlaViewModel> SlaByPriority { get; } = [];
    public ObservableCollection<QualityIssueViewModel> QualityIssues { get; } = [];

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _subtitle = "";
    [ObservableProperty] private string _qualitySummary = "";
    [ObservableProperty] private bool _openAfterExport = true;
    [ObservableProperty] private string _lastExport = "";

    public void Load(KpiReport report, ImportResult import)
    {
        _report = report;
        _import = import;
        Title = report.Title;
        Subtitle = string.Join("  ·  ", new[] { report.Organisation, report.PeriodLabel, report.SourceName }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

        Tiles.Clear();
        foreach (var t in report.Tiles) Tiles.Add(new TileViewModel(t));
        Highlights.Clear();
        foreach (var h in report.Highlights) Highlights.Add(h);

        BuildCharts();

        SlaByPriority.Clear();
        foreach (var p in report.SlaByPriority)
            SlaByPriority.Add(new PrioritySlaViewModel(p.Priority.Label(), p.ResponseTarget, p.ResolutionTarget, p.Opened, p.Resolved,
                Format.Percent(p.ResponseSlaPercent), Format.Percent(p.ResolutionSlaPercent), Format.Hours(p.MttrMedianHours), p.OpenPastTarget));

        Breakdowns.Clear();
        foreach (var b in report.Breakdowns)
            Breakdowns.Add(new BreakdownViewModel(b.Dimension, b.Rows.Select(r => new BreakdownRowViewModel(r.Name, r.Opened, r.Resolved,
                r.Backlog, Format.Percent(r.SharePercent), Format.Hours(r.MttrMedianHours), Format.Percent(r.ResolutionSlaPercent),
                Format.Percent(r.ResponseSlaPercent))).ToList()));

        QualityIssues.Clear();
        foreach (var i in report.Quality.Issues)
            QualityIssues.Add(new QualityIssueViewModel(i.Severity.ToString(), i.Message, i.Count,
                string.Join(", ", i.ExampleRows) + (i.Count > i.ExampleRows.Count ? ", …" : "")));
        QualitySummary = $"{report.Quality.ImportedRows:#,0} of {report.Quality.SourceRows:#,0} rows used " +
                         $"({report.Quality.SkippedRows:#,0} skipped). Dates read {report.Quality.DateOrderUsed}. " +
                         $"Clean rows: {report.Quality.Score:0.#}%.";
        LastExport = "";
    }

    /// <summary>
    /// Creates fresh chart models. OxyPlot lets a model belong to one chart control only, so the
    /// charts are rebuilt whenever the dashboard page is shown again.
    /// </summary>
    public void BuildCharts()
    {
        if (_report is null) return;
        Charts.Clear();
        var report = _report!;
        Charts.Add(new ChartViewModel("Tickets opened and resolved", $"{report.TrendGranularity} counts", PlotFactory.Volume(report)));
        Charts.Add(new ChartViewModel("Open backlog", "Open tickets at the end of each period", PlotFactory.Backlog(report)));
        Charts.Add(new ChartViewModel("Resolution SLA over time", "% of resolved tickets fixed within target", PlotFactory.SlaTrend(report)));
        Charts.Add(new ChartViewModel("Resolution SLA by priority", "Dashed line is the SLA target", PlotFactory.SlaByPriority(report)));
        Charts.Add(new ChartViewModel("Backlog age", "Open tickets at period end, by age", PlotFactory.Aging(report)));
        Charts.Add(new ChartViewModel("Top categories", "Tickets opened in the period", PlotFactory.TopBreakdown(report, KpiCalculator.DimCategory, report.Settings.TopN)));
        Charts.Add(new ChartViewModel("Top assignment groups", "Tickets opened in the period", PlotFactory.TopBreakdown(report, KpiCalculator.DimGroup, report.Settings.TopN)));
    }

    public bool HasReport => _report is not null;

    private string DefaultName(string ext) => _report is null ? "itil-report." + ext
        : $"itil-report-{_report.PeriodStart:yyyyMMdd}-{_report.PeriodLastDay:yyyyMMdd}.{ext}";

    [RelayCommand]
    private Task ExportHtmlAsync() => ExportAsync("HTML report (*.html)|*.html", "html",
        (r, _, path) => HtmlReportExporter.Export(r, path));

    [RelayCommand]
    private Task ExportPdfAsync() => ExportAsync("PDF document (*.pdf)|*.pdf", "pdf",
        (r, _, path) => PdfReportExporter.Export(r, path));

    [RelayCommand]
    private Task ExportExcelAsync() => ExportAsync("Excel workbook (*.xlsx)|*.xlsx", "xlsx",
        (r, i, path) => ExcelReportExporter.Export(r, i.Tickets, path));

    private async Task ExportAsync(string filter, string ext, Action<KpiReport, ImportResult, string> write)
    {
        if (_report is null || _import is null) return;
        var path = _dialogs.SaveFile("Save report", filter, DefaultName(ext));
        if (path is null) return;
        var report = _report;
        var import = _import;
        try
        {
            await _main.RunBusyAsync("Saving " + Path.GetFileName(path) + "…", () => Task.Run(() => write(report, import, path)));
            LastExport = "Saved " + path;
            _main.StatusText = LastExport;
            if (OpenAfterExport) _dialogs.OpenWithShell(path);
        }
        catch (IOException ex)
        {
            _dialogs.Error("The report couldn't be saved. If that file is open in another program, close it and try again.\n\n" + ex.Message);
        }
        catch (Exception ex)
        {
            _dialogs.Error("The report couldn't be saved.\n\n" + ex.Message);
        }
    }

    [RelayCommand]
    private void ChangeSettings() => _main.GoTo(Step.Settings);
}
