using System.Globalization;

namespace LedgerAndroid.Src.Converters;

/// <summary>
/// Converts a boolean to a <see cref="Color"/> resolved from <c>Colors.xaml</c> resource keys.
/// Pass <c>ConverterParameter="TrueKey|FalseKey"</c> (defaults to <c>"Primary|SecondaryContainer"</c>).
/// </summary>
public class BoolToColorConverter : IValueConverter
{
    private const string DefaultTrueKey = "Primary";
    private const string DefaultFalseKey = "SecondaryContainer";

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isTrue = value is true;
        var parts = parameter?.ToString()?.Split('|');
        var trueKey = parts is { Length: > 0 } && !string.IsNullOrWhiteSpace(parts[0])
            ? parts[0].Trim()
            : DefaultTrueKey;
        var falseKey = parts is { Length: > 1 } && !string.IsNullOrWhiteSpace(parts[1])
            ? parts[1].Trim()
            : DefaultFalseKey;

        return ResolveResourceColor(isTrue ? trueKey : falseKey);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static Color? ResolveResourceColor(string key)
    {
        if (Application.Current?.Resources != null &&
            Application.Current.Resources.TryGetValue(key, out var resource))
        {
            if (resource is Color color)
                return color;
            if (resource is SolidColorBrush brush)
                return brush.Color;
        }

        return null;
    }
}
