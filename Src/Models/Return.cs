namespace LedgerAndroid.Src.Models;

public sealed class Return
{
    public string Month { get; set; } = string.Empty;
    public string SalespersonRaw { get; set; } = string.Empty;
    public string SalespersonId { get; set; } = string.Empty;  // e.g. "SMN00001"
    public DateTime BillDate { get; set; }
    public string BillRefNo { get; set; } = string.Empty;
    public string PartyName { get; set; } = string.Empty;
    public string PartyId { get; set; } = string.Empty;        // Generated deterministic ID
    public decimal NetSales { get; set; }
    public string Reason { get; set; } = string.Empty;

    public bool IsUnmatched => string.IsNullOrWhiteSpace(SalespersonId);

    public PaymentStatus PaymentStatus { get; internal set; }
}
