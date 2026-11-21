namespace LedgerAndroid.Src.Models;

public sealed class Amendment
{
    public DateTime BillDate { get; init; }
    public string BillRefNo { get; init; } = string.Empty;
    public string PartyName { get; init; } = string.Empty;
    public decimal NetSales { get; init; }
    public string AmendmentText { get; init; } = string.Empty;
}