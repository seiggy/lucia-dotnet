using System.Globalization;
using Avalonia.Data.Converters;

namespace LuciaMemberApp.Converters;

/// <summary>Dims content that's turned off: true is fully opaque, false is 45%.</summary>
public sealed class BoolToOpacityConverter : IValueConverter
{
    public static BoolToOpacityConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true ? 1.0 : 0.45;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
