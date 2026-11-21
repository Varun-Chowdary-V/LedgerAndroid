namespace LedgerAndroid.Src.Models;

public sealed class Return
{
    public string Month { get; init; } = string.Empty;
    public string SalespersonRaw { get; init; } = string.Empty;
    public string SalespersonCanonical { get; init; } = string.Empty;
    public DateTime BillDate { get; init; }
    public string BillRefNo { get; init; } = string.Empty;
    public string PartyName { get; init; } = string.Empty;
    public decimal NetSales { get; init; }
    public string Reason { get; init; } = string.Empty;

    public bool IsUnmatched => string.IsNullOrWhiteSpace(SalespersonCanonical);
}