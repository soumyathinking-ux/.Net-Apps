using System.IO;
using System.Windows;
using System.Windows.Threading;
using DataProfiler.App.Services;
using DataProfiler.App.ViewModels;

namespace DataProfiler.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;

        // --smoke <data file> <output folder>: open the window, load the file, save a screenshot of every
        // page in light and dark, then exit. Used by CI to check the real window on Windows.
        var smoke = e.Args.Length >= 3 && e.Args[0] == "--smoke";
        var settings = smoke ? new AppSettings() : AppSettings.Load();
        ThemeService.Apply(settings.Theme);

        var vm = new MainViewModel(settings);
        var window = new MainWindow(vm);
        MainWindow = window;
        window.Show();

        if (smoke)
        {
            int code;
            try
            {
                code = await SmokeRunner.RunAsync(window, vm, e.Args[1], e.Args[2]);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(e.Args[2]);
                File.WriteAllText(Path.Combine(e.Args[2], "smoke-error.txt"), ex.ToString());
                code = 1;
            }
            Shutdown(code);
            return;
        }

        var file = e.Args.FirstOrDefault(a => !a.StartsWith('-') && File.Exists(a));
        if (file is not null) await vm.LoadFileAsync(file);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DataProfiler");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "errors.log"), $"{DateTime.Now:u} {e.Exception}\n\n");
        }
        catch (Exception)
        {
            // Logging must never cause a second failure.
        }
        DialogService.ShowError("Something went wrong, but your work is safe. The details were saved to errors.log in %AppData%\\DataProfiler.\n\n" + e.Exception.Message);
    }
}
