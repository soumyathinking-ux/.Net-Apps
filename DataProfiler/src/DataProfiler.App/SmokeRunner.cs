using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DataProfiler.App.Services;
using DataProfiler.App.ViewModels;

namespace DataProfiler.App;

/// <summary>
/// Renders every page of the real window to PNG files so the UI can be checked without a person at the screen.
/// Mica is drawn by Windows and isn't captured, so the shots are laid over the theme's base colour.
/// </summary>
internal static class SmokeRunner
{
    public static async Task<int> RunAsync(MainWindow window, MainViewModel vm, string dataFile, string outDir)
    {
        Directory.CreateDirectory(outDir);
        window.Width = 1440;
        window.Height = 900;
        window.WindowState = WindowState.Normal;
        await Idle();
        Save(window, Path.Combine(outDir, "00-home-light.png"));

        if (!await vm.LoadFileAsync(Path.GetFullPath(dataFile)))
        {
            File.WriteAllText(Path.Combine(outDir, "smoke-error.txt"), "The file could not be loaded.");
            return 1;
        }

        var report = new List<string> { $"File: {vm.FileTitle}", vm.FileSubtitle, $"Quality: {vm.QualityScore:0} ({vm.QualityGrade})", $"Findings: {vm.FindingsCounts}" };
        foreach (var theme in new[] { "Light", "Dark" })
        {
            ThemeService.Apply(theme);
            await Idle();
            var n = 1;
            foreach (var page in vm.Pages)
            {
                vm.SelectedPage = page;
                await Idle();
                await Task.Delay(250);
                await Idle();
                var file = Path.Combine(outDir, $"{(theme == "Light" ? 1 : 2)}{n++}-{page.Key.ToString().ToLowerInvariant()}-{theme.ToLowerInvariant()}.png");
                Save(window, file);
                report.Add($"Rendered {Path.GetFileName(file)}");
            }
        }
        File.WriteAllLines(Path.Combine(outDir, "smoke-report.txt"), report);
        return 0;
    }

    private static Task Idle() =>
        Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    private static void Save(Window window, string path)
    {
        if (window.Content is not FrameworkElement root) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var w = Math.Max(1, (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX));
        var h = Math.Max(1, (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var size = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            dc.DrawRectangle(Application.Current.TryFindResource("BaseBrush") as Brush ?? Brushes.White, null, size);
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, size);
        }
        var bmp = new RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
