using System.Globalization;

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

public enum DatePeriod
{
    AllTime,
    Weekly,
    Monthly,
    Yearly,
    Last6Months,
    LastFinancialYear
}

public record PeriodOption(DatePeriod Period, string Label);

public static class DateRangeHelper
{
    public static readonly IReadOnlyList<PeriodOption> Options = new List<PeriodOption>
    {
        new(DatePeriod.AllTime, "All time"),
        new(DatePeriod.Weekly, "This week"),
        new(DatePeriod.Monthly, "This month"),
        new(DatePeriod.Yearly, "This year"),
        new(DatePeriod.Last6Months, "Last 6 months"),
        new(DatePeriod.LastFinancialYear, "Last financial year")
    };

    /// <summary>
    /// Returns an inclusive (From, To) range. Null/null means no date restriction.
    /// Financial year follows the Indian convention: 1 April - 31 March.
    /// </summary>
    public static (DateTime? From, DateTime? To) GetRange(DatePeriod period, DateTime? now = null)
    {
        var today = (now ?? DateTime.Now).Date;
        var endOfToday = today.AddDays(1).AddTicks(-1);

        switch (period)
        {
            case DatePeriod.Weekly:
                // Week starts on Monday
                int diff = ((int)today.DayOfWeek + 6) % 7;
                return (today.AddDays(-diff), endOfToday);

            case DatePeriod.Monthly:
                return (new DateTime(today.Year, today.Month, 1), endOfToday);

            case DatePeriod.Yearly:
                return (new DateTime(today.Year, 1, 1), endOfToday);

            case DatePeriod.Last6Months:
                return (today.AddMonths(-6), endOfToday);

            case DatePeriod.LastFinancialYear:
                // FY starting year of the *current* FY, then step back one year
                int currentFyStart = today.Month >= 4 ? today.Year : today.Year - 1;
                int lastFyStart = currentFyStart - 1;
                return (new DateTime(lastFyStart, 4, 1),
                        new DateTime(lastFyStart + 1, 3, 31).AddDays(1).AddTicks(-1));

            default:
                return (null, null);
        }
    }
}
