using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ItilReportBuilder.App.ViewModels;

namespace ItilReportBuilder.App.Views;

public partial class ImportView : UserControl
{
    private static readonly Brush IdleBorder = new SolidColorBrush(Color.FromRgb(0xB8, 0xC4, 0xD6));

    public ImportView() => InitializeComponent();

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        DropZone.BorderBrush = (Brush)FindResource("AccentBrush");
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => DropZone.BorderBrush = IdleBorder;

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropZone.BorderBrush = IdleBorder;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files && DataContext is ImportViewModel vm)
            await vm.OpenFileAsync(files[0]);
    }

    /// <summary>The preview uses safe column names (C0, C1, …); show the file's own headings instead.</summary>
    private void OnAutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (DataContext is ImportViewModel vm && vm.PreviewHeaders.TryGetValue(e.PropertyName, out var header))
            e.Column.Header = new TextBlock { Text = header }; // a plain string would lose underscores (access keys)
        e.Column.MaxWidth = 320;
    }
}
