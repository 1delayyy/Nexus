using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Nexus.Converters;

/// <summary>true -> Collapsed, false -> Visible (the inverse of the built-in converter).</summary>
public class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b ? (b ? Visibility.Collapsed : Visibility.Visible) : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}