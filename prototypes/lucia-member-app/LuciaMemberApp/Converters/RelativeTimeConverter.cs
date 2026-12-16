using System.Globalization;
using Avalonia.Data.Converters;

namespace LuciaMemberApp.Converters;

/// <summary>
/// "just now", "12 min ago", today's time, "Yesterday 3:00 PM", then a short date.
/// With the parameter "short" (phone rows), older times drop the clock time like Messages does: "Yesterday", "Mon", "Dec 2".
/// </summary>
public sealed class RelativeTimeConverter : IValueConverter
{
    public static RelativeTimeConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not DateTime time)
        {
            return null;
        }

        var local = time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc).ToLocalTime() : time.ToLocalTime();
        var age = DateTime.Now - local;
        return age.TotalMinutes < 1 ? "just now"
            : age.TotalHours < 1 ? $"{(int)age.TotalMinutes} min ago"
            : local.Date == DateTime.Today ? local.ToString("t", culture)
            : parameter is "short" ? (local.Date == DateTime.Today.AddDays(-1) ? "Yesterday"
                : age.TotalDays < 7 ? local.ToString("ddd", culture) : local.ToString("MMM d", culture))
            : local.Date == DateTime.Today.AddDays(-1) ? $"Yesterday {local.ToString("t", culture)}"
            : $"{local.ToString("MMM d", culture)}, {local.ToString("t", culture)}";
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

