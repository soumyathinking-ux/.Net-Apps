using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace DataProfiler.App;

/// <summary>Visible when the value is "something": true, a non-empty string, a non-empty list or a positive number.</summary>
public sealed class HasValueToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var has = value switch
        {
            null => false,
            bool b => b,
            string s => s.Length > 0,
            int i => i > 0,
            double d => d > 0,
            ICollection c => c.Count > 0,
            _ => true,
        };
        return has ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A navigation entry is available when it doesn't need data or data is loaded.</summary>
public sealed class NavEnabledConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [bool needsData, bool hasData] ? !needsData || hasData : true;

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}
