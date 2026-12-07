using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace LuciaMemberApp.Converters;

/// <summary>
/// Renders Lucia's reply as Markdown (lists, tables, emphasis, code). One engine per call so
/// each reply gets its own control tree.
/// </summary>
public sealed class MarkdownConverter : IValueConverter
{
    public static MarkdownConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string { Length: > 0 } text ? new Markdown.Avalonia.Markdown().Transform(text) : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
