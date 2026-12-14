using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ItilReportBuilder.Core.Kpi;

namespace ItilReportBuilder.App.Services;

/// <summary>
/// Remembers report settings (SLA targets, business hours, titles) between runs in
/// %AppData%\ItilReportBuilder\settings.json. The report period is not saved because it belongs to a file.
/// </summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FolderPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ItilReportBuilder");

    private static string FilePath => Path.Combine(FolderPath, "settings.json");

    public static ReportSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<ReportSettings>(File.ReadAllText(FilePath), Options);
                if (loaded is not null && loaded.SlaTargets.Count > 0)
                {
                    loaded.From = null;
                    loaded.To = null;
                    return loaded;
                }
            }
        }
        catch (Exception)
        {
            // A damaged settings file should never stop the app from opening.
        }
        return new ReportSettings();
    }

    public static void Save(ReportSettings settings)
    {
        try
        {
            Directory.CreateDirectory(FolderPath);
            var copy = settings.Clone();
            copy.From = null;
            copy.To = null;
            File.WriteAllText(FilePath, JsonSerializer.Serialize(copy, Options));
        }
        catch (Exception)
        {
            // Saving preferences is best effort.
        }
    }
}
