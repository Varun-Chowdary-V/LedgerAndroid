namespace LedgerAndroid.Src.Models;

public sealed class Return
{
    public string Month { get; set; } = string.Empty;
    public string SalespersonRaw { get; set; } = string.Empty;
    public string SalespersonCanonical { get; set; } = string.Empty;
    public DateTime BillDate { get; set; }
    public string BillRefNo { get; set; } = string.Empty;
    public string PartyName { get; set; } = string.Empty;
    public decimal NetSales { get; set; }
    public string Reason { get; set; } = string.Empty;

    public bool IsUnmatched => string.IsNullOrWhiteSpace(SalespersonCanonical);

    public PaymentStatus PaymentStatus { get; internal set; }
}