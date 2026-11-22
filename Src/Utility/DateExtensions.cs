namespace LedgerAndroid.Src.Utility;

public static class DateExtensions
{
    // Excel epoch: January 0, 1900 (but Excel incorrectly treats 1900 as leap year)
    // So serial 1 = Jan 1, 1900, serial 60 = Feb 29, 1900 (non-existent), serial 61 = Mar 1, 1900
    private static readonly DateTime ExcelEpoch = new DateTime(1899, 12, 30);

    public static DateTime FromExcelSerial(double serial)
    {
        if (serial < 1)
            return DateTime.MinValue;

        // Excel has a bug: it treats 1900 as a leap year
        // For serial >= 61, we need to subtract one day
        var daysToAdd = serial >= 61 ? serial - 1 : serial;
        return ExcelEpoch.AddDays(daysToAdd);
    }

    public static DateTime? FromExcelSerialNullable(double serial)
    {
        if (serial < 1)
            return null;
        return FromExcelSerial(serial);
    }

    public static DateTime? FromExcelSerialNullable(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (double.TryParse(value, out var serial))
            return FromExcelSerialNullable(serial);

        // Try parsing as DateTime directly
        if (DateTime.TryParse(value, out var dt))
            return dt;

        return null;
    }

    public static double ToExcelSerial(DateTime date)
    {
        var days = (date - ExcelEpoch).TotalDays;
        // Adjust for Excel 1900 leap year bug
        return days >= 61 ? days + 1 : days;
    }

}