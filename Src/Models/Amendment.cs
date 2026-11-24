namespace LedgerAndroid.Src.Models;

public sealed class Amendment
{
    public DateTime BillDate { get; set; }
    public string BillRefNo { get; set; } = string.Empty;
    public string PartyName { get; set; } = string.Empty;
    public string PartyId { get; set; } = string.Empty;        // Generated deterministic ID
    public decimal NetSales { get; set; }
    public string AmendmentText { get; set; } = string.Empty;
}
