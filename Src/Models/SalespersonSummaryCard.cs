namespace LedgerAndroid.Src.Models;

using LedgerAndroid.Src.Utility;

public sealed class SalespersonSummaryCard
{
    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string DisplayWithId => string.IsNullOrWhiteSpace(DisplayName) ? Id : $"{Id} - {DisplayName}";

    public int BillCount { get; init; }
    public decimal TotalSalesAmount { get; init; }
    public string TotalSalesDisplay => CurrencyFormatter.Format(TotalSalesAmount);

    public decimal NetSalesAmount => TotalSalesAmount + ReturnsAmount;
    public string NetSalesDisplay => CurrencyFormatter.Format(NetSalesAmount);
    public string GrossAndBillsDisplay => ReturnsAmount < 0
        ? $"Gross {TotalSalesDisplay} · {BillCount:N0} bills"
        : $"{BillCount:N0} bills";

    public int PaidCount { get; init; }
    public decimal PaidAmount { get; init; }
    public string PaidDisplay => CurrencyFormatter.Format(PaidAmount);

    public int NotReceivedCount { get; init; }
    public decimal NotReceivedAmount { get; init; }
    public string NotReceivedDisplay => CurrencyFormatter.Format(NotReceivedAmount);

    public int ReturnsCount { get; init; }
    public decimal ReturnsAmount { get; init; }
    public string ReturnsDisplay => CurrencyFormatter.Format(ReturnsAmount);
}
