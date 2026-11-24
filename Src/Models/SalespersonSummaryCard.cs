namespace LedgerAndroid.Src.Models;

using System.Globalization;

public sealed class SalespersonSummaryCard
{
    private static readonly CultureInfo IndiaCulture = new("en-IN");

    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string DisplayWithId => string.IsNullOrWhiteSpace(DisplayName) ? Id : $"{Id} - {DisplayName}";

    public int BillCount { get; init; }
    public decimal TotalSalesAmount { get; init; }
    public string TotalSalesDisplay => TotalSalesAmount.ToString("C", IndiaCulture);

    public int PaidCount { get; init; }
    public decimal PaidAmount { get; init; }
    public string PaidDisplay => PaidAmount.ToString("C", IndiaCulture);

    public int NotReceivedCount { get; init; }
    public decimal NotReceivedAmount { get; init; }
    public string NotReceivedDisplay => NotReceivedAmount.ToString("C", IndiaCulture);

    public int ReturnsCount { get; init; }
    public decimal ReturnsAmount { get; init; }
    public string ReturnsDisplay => ReturnsAmount.ToString("C", IndiaCulture);
}
