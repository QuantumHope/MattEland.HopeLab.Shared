using System.Collections.Concurrent;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace MattEland.HopeLab.Avalonia.Navigation;

/// <summary>Turns a <see cref="RailItem.Icon"/>'s path data into a geometry, parsing each icon once.</summary>
internal sealed class RailIconConverter : IValueConverter
{
    public static readonly RailIconConverter Instance = new();

    private static readonly ConcurrentDictionary<string, Geometry> Parsed = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string data ? Parsed.GetOrAdd(data, Geometry.Parse) : null;

    /// <summary>Whether <paramref name="data"/> parses as path data, so a typo shows when the place is made.</summary>
    public static bool IsValid(string data)
    {
        try
        {
            Parsed.GetOrAdd(data, Geometry.Parse);
            return true;
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
