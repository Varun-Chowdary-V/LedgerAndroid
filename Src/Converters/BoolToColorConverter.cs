using System.Globalization;

namespace LedgerAndroid.Src.Converters;

public class BoolToColorConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isTrue = value is true;
        var param = parameter?.ToString() ?? "#512BD4|#EFEAFB";
        var parts = param.Split('|');
        var trueStr = parts.Length > 0 ? parts[0].Trim() : "#512BD4";
        var falseStr = parts.Length > 1 ? parts[1].Trim() : "#EFEAFB";

        var chosenStr = isTrue ? trueStr : falseStr;
        if (Color.TryParse(chosenStr, out var color))
            return color;

        return isTrue ? Colors.Purple : Colors.Transparent;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
