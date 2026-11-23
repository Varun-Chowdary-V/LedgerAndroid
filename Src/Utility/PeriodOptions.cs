using System.Globalization;

namespace LedgerAndroid.Src.Utility;

public enum FilterMode
{
    AllTime,
    Monthly,
    FinancialYear,
    Custom
}

/// <summary>One calendar month in the "Monthly" dropdown.</summary>
public sealed record MonthOption(int Year, int Month)
{
    public string Label => new DateTime(Year, Month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    public (DateTime From, DateTime To) Range
    {
        get
        {
            var from = new DateTime(Year, Month, 1);
            return (from, from.AddMonths(1).AddTicks(-1));
        }
    }
}

/// <summary>One Indian financial year (1 April - 31 March) in the "Financial Year" dropdown.</summary>
public sealed record FinancialYearOption(int StartYear)
{
    public string Label => $"FY {StartYear}-{(StartYear + 1) % 100:D2}";

    public (DateTime From, DateTime To) Range =>
        (new DateTime(StartYear, 4, 1), new DateTime(StartYear + 1, 4, 1).AddTicks(-1));
}

public static class PeriodOptions
{
    /// <summary>Current month followed by the previous (count - 1) months, newest first.</summary>
    public static List<MonthOption> BuildMonths(int count = 24, DateTime? now = null)
    {
        var first = (now ?? DateTime.Now).Date;
        first = new DateTime(first.Year, first.Month, 1);

        var list = new List<MonthOption>(count);
        for (int i = 0; i < count; i++)
        {
            var d = first.AddMonths(-i);
            list.Add(new MonthOption(d.Year, d.Month));
        }
        return list;
    }

    /// <summary>Current financial year followed by previous ones, newest first.</summary>
    public static List<FinancialYearOption> BuildFinancialYears(int count = 6, DateTime? now = null)
    {
        var today = (now ?? DateTime.Now).Date;
        int currentStart = today.Month >= 4 ? today.Year : today.Year - 1;

        var list = new List<FinancialYearOption>(count);
        for (int i = 0; i < count; i++)
            list.Add(new FinancialYearOption(currentStart - i));
        return list;
    }
}
