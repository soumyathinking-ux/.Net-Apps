using System.IO;
using System.Windows;
using Microsoft.Win32;
using DataProfiler.Core.Import;

namespace DataProfiler.App.Services;

public static class DialogService
{
    public static string? PickDataFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open a data file",
            Filter = FileLoader.OpenFileFilter,
            CheckFileExists = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public static string? PickSavePath(string title, string suggestedName, string filter)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            FileName = suggestedName,
            Filter = filter,
            AddExtension = true,
            OverwritePrompt = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public static void ShowError(string message) =>
        MessageBox.Show(message, "Data Profiler", MessageBoxButton.OK, MessageBoxImage.Warning);

    public static void OpenInShell(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    }
}
