using System.Collections.ObjectModel;
using System.Data;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ItilReportBuilder.App.Services;
using ItilReportBuilder.Core.Import;
using ItilReportBuilder.Core.Sample;

namespace ItilReportBuilder.App.ViewModels;

/// <summary>Step 1: choose a file (browse, drag and drop, or the built-in sample) and preview it.</summary>
public sealed partial class ImportViewModel : ObservableObject
{
    private const int PreviewRows = 200;
    private readonly MainViewModel _main;
    private readonly IDialogService _dialogs;
    private bool _suppressSheetReload;

    public ImportViewModel(MainViewModel main, IDialogService dialogs)
    {
        _main = main;
        _dialogs = dialogs;
    }

    public ObservableCollection<string> SheetNames { get; } = [];

    /// <summary>Column captions for the preview grid, keyed by the safe column names C0, C1, ….</summary>
    public Dictionary<string, string> PreviewHeaders { get; } = [];

    [ObservableProperty]
    private string? _filePath;

    [ObservableProperty]
    private string? _selectedSheet;

    [ObservableProperty]
    private DataView? _preview;

    [ObservableProperty]
    private string _summary = "";

    [ObservableProperty]
    private bool _hasTable;

    public bool HasSheets => SheetNames.Count > 1;

    public string FileName => FilePath is null ? "" : Path.GetFileName(FilePath);

    partial void OnFilePathChanged(string? value) => OnPropertyChanged(nameof(FileName));

    partial void OnSelectedSheetChanged(string? value)
    {
        if (_suppressSheetReload || value is null || FilePath is null) return;
        _ = LoadAsync(FilePath, value);
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        var path = _dialogs.OpenFile("Choose an incident export",
            "Incident exports (*.csv;*.tsv;*.txt;*.xlsx;*.xlsm)|*.csv;*.tsv;*.txt;*.xlsx;*.xlsm|All files (*.*)|*.*");
        if (path is not null) await OpenFileAsync(path);
    }

    /// <summary>Writes the fictional sample incidents to a temp folder and loads them.</summary>
    [RelayCommand]
    private async Task LoadSampleAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ItilReportBuilder");
        var path = Path.Combine(folder, "sample-incidents.csv");
        await _main.RunBusyAsync("Creating sample data…", () => Task.Run(() =>
        {
            Directory.CreateDirectory(folder);
            SampleDataGenerator.WriteCsv(SampleDataGenerator.Generate(), path);
        }));
        await OpenFileAsync(path);
    }

    public async Task OpenFileAsync(string path)
    {
        var ext = Path.GetExtension(path);
        if (!TableReader.SupportedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            _dialogs.Error($"{Path.GetFileName(path)} isn't a file type I can read.\n\nSave it as CSV or Excel (.xlsx) and try again.");
            return;
        }

        _suppressSheetReload = true;
        SheetNames.Clear();
        SelectedSheet = null;
        if (TableReader.IsExcel(path))
        {
            try
            {
                foreach (var s in ExcelTableReader.SheetNames(path)) SheetNames.Add(s);
            }
            catch (Exception ex)
            {
                _suppressSheetReload = false;
                _dialogs.Error("That workbook couldn't be opened. If it's open in Excel, close it and try again.\n\n" + ex.Message);
                return;
            }
        }
        OnPropertyChanged(nameof(HasSheets));
        _suppressSheetReload = false;
        await LoadAsync(path, null);
    }

    private async Task LoadAsync(string path, string? sheet)
    {
        RawTable? table = null;
        try
        {
            await _main.RunBusyAsync("Reading " + Path.GetFileName(path) + "…",
                async () => table = await Task.Run(() => TableReader.Read(path, sheet)));
        }
        catch (Exception ex)
        {
            _dialogs.Error("That file couldn't be read. If it's open in another program, close it and try again.\n\n" + ex.Message);
            return;
        }
        if (table is null) return;
        if (table.Headers.Count == 0 || table.RowCount == 0)
        {
            _dialogs.Error("That file has no rows to read. Check it has a header row followed by one row per ticket.");
            return;
        }

        FilePath = path;
        if (sheet is null && SheetNames.Count > 0)
        {
            _suppressSheetReload = true;
            SelectedSheet = SheetNames.FirstOrDefault(s => table.SourceName.EndsWith("[" + s + "]", StringComparison.Ordinal))
                            ?? SheetNames[0];
            _suppressSheetReload = false;
        }
        BuildPreview(table);
        HasTable = true;
        Summary = $"{table.RowCount:#,0} rows and {table.Headers.Count} columns. Showing the first {Math.Min(PreviewRows, table.RowCount)}.";
        _main.OnTableLoaded(table);
    }

    private void BuildPreview(RawTable table)
    {
        PreviewHeaders.Clear();
        var dt = new DataTable();
        for (int c = 0; c < table.Headers.Count; c++)
        {
            var name = "C" + c;
            PreviewHeaders[name] = table.Headers[c];
            dt.Columns.Add(name, typeof(string));
        }
        foreach (var row in table.Rows.Take(PreviewRows))
        {
            var values = new object[table.Headers.Count];
            for (int c = 0; c < values.Length; c++)
            {
                var v = c < row.Length ? row[c] : null;
                values[c] = v switch
                {
                    null => "",
                    DateTime d => d.ToString("yyyy-MM-dd HH:mm"),
                    _ => Convert.ToString(v, System.Globalization.CultureInfo.CurrentCulture) ?? "",
                };
            }
            dt.Rows.Add(values);
        }
        Preview = dt.DefaultView;
    }

    [RelayCommand]
    private void Continue() => _main.GoTo(Step.Mapping);
}
