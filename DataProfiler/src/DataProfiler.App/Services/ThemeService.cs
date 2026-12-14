using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace DataProfiler.App.Services;

/// <summary>
/// Switches between the light and dark glass themes. WPF UI restyles its Fluent controls, and the
/// app's own glass palette (Themes/Light.xaml or Themes/Dark.xaml) is swapped in alongside it.
/// The accent is always Microsoft blue #0078D4, whatever the Windows accent colour is.
/// </summary>
public static class ThemeService
{
    public static readonly Color MicrosoftBlue = Color.FromRgb(0x00, 0x78, 0xD4);

    public static bool IsDark { get; private set; }

    public static event EventHandler? Changed;

    public static bool SystemPrefersDark()
    {
        try
        {
            return ApplicationThemeManager.GetSystemTheme() is SystemTheme.Dark or SystemTheme.HCBlack or SystemTheme.Glow or SystemTheme.CapturedMotion;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Applies "System", "Light" or "Dark".</summary>
    public static void Apply(string choice)
    {
        var dark = choice switch
        {
            "Dark" => true,
            "Light" => false,
            _ => SystemPrefersDark(),
        };
        IsDark = dark;
        var theme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        try
        {
            ApplicationThemeManager.Apply(theme, WindowBackdropType.Mica, false);
            ApplicationAccentColorManager.Apply(MicrosoftBlue, theme, false, false);
        }
        catch (Exception)
        {
            // Older Windows builds without Mica still get the colours below.
        }
        SwapPalette(dark);
        Changed?.Invoke(null, EventArgs.Empty);
    }

    private static void SwapPalette(bool dark)
    {
        var merged = Application.Current.Resources.MergedDictionaries;
        // Match only this app's palette (Themes/Light.xaml or Themes/Dark.xaml), never WPF UI's own Theme/Light.xaml.
        var current = merged.FirstOrDefault(d => d.Source is { } s && !s.OriginalString.Contains("Wpf.Ui", StringComparison.OrdinalIgnoreCase) &&
            (s.OriginalString.EndsWith("Themes/Light.xaml", StringComparison.OrdinalIgnoreCase) || s.OriginalString.EndsWith("Themes/Dark.xaml", StringComparison.OrdinalIgnoreCase)));
        var next = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/DataProfiler;component/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute),
        };
        if (current is null) merged.Add(next);
        else merged[merged.IndexOf(current)] = next;
    }
}
