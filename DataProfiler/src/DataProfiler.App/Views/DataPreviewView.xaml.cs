using System.Windows.Controls;
using DataProfiler.App.ViewModels;

namespace DataProfiler.App.Views;

public partial class DataPreviewView
{
    public DataPreviewView() => InitializeComponent();

    /// <summary>Grid columns are named c0, c1… so any header text is safe; show the real header instead.</summary>
    private void OnAutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (DataContext is MainViewModel vm && e.PropertyName.StartsWith('c') && int.TryParse(e.PropertyName[1..], out var i) && i < vm.PreviewHeaders.Count)
            e.Column.Header = vm.PreviewHeaders[i];
        e.Column.MaxWidth = 320;
    }
}
