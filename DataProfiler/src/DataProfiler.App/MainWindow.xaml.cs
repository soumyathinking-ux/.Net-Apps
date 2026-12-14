using System.ComponentModel;
using System.IO;
using System.Windows;
using DataProfiler.App.ViewModels;
using DataProfiler.App.Views;
using DataProfiler.Core.Import;

namespace DataProfiler.App;

public partial class MainWindow
{
    private readonly MainViewModel _vm;
    private readonly Dictionary<PageKey, FrameworkElement> _views = [];

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        vm.PropertyChanged += OnViewModelChanged;
        ShowPage(vm.SelectedPage.Key);

        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        DragLeave += (_, _) => DropHint.Visibility = Visibility.Collapsed;
        Drop += OnDrop;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedPage)) ShowPage(_vm.SelectedPage.Key);
    }

    private void ShowPage(PageKey key)
    {
        if (!_views.TryGetValue(key, out var view))
        {
            view = key switch
            {
                PageKey.Home => new HomeView(),
                PageKey.Overview => new OverviewView(),
                PageKey.Findings => new FindingsView(),
                PageKey.Columns => new ColumnsView(),
                PageKey.Relationships => new RelationshipsView(),
                PageKey.Trends => new TrendsView(),
                PageKey.Data => new DataPreviewView(),
                _ => new SettingsView(),
            };
            view.DataContext = _vm;
            _views[key] = view;
        }
        PageHost.Content = view;
    }

    private static string? DroppedFile(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files ? files[0] : null;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var file = DroppedFile(e);
        var ok = file is not null && FileLoader.IsSupported(file) && !_vm.IsBusy;
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        DropHint.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropHint.Visibility = Visibility.Collapsed;
        var file = DroppedFile(e);
        if (file is not null && File.Exists(file)) await _vm.LoadFileAsync(file);
    }
}
