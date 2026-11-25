using System.Globalization;

namespace LedgerAndroid.Src.Utility;

/// <summary>
/// Formats currency amounts in Indian Rupee notation with consistent leading minus (<c>-₹1,234.00</c>).
/// </summary>
public static class CurrencyFormatter
{
    private static readonly CultureInfo IndiaCurrencyCulture = CreateIndiaCulture();

    private static CultureInfo CreateIndiaCulture()
    {
        var culture = (CultureInfo)new CultureInfo("en-IN").Clone();
        culture.NumberFormat.CurrencyNegativePattern = 1; // -$n => -₹1,234.00
        return culture;
    }

    public static string Format(decimal amount) => amount.ToString("C", IndiaCurrencyCulture);
}
