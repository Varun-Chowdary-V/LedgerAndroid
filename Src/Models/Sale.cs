namespace LedgerAndroid.Src.Models;

public class Sale
{
    // Raw columns from workbook (A-S, 19 columns)
    public string Month { get; set; } = string.Empty;
    public string SalespersonRaw { get; set; } = string.Empty; // Raw name from workbook
    public string SalespersonId { get; set; } = string.Empty;  // e.g. "SMN00001"
    public DateTime BillDate { get; set; }
    public string BillRefNo { get; set; } = string.Empty;
    public string PartyName { get; set; } = string.Empty;
    public string PartyId { get; set; } = string.Empty;        // Generated deterministic ID
    public decimal NetSales { get; set; }
    public decimal CrAdj { get; set; }
    public DeliveryStatus DeliveryStatus { get; set; }
    public GrnRequired GrnRequired { get; set; }
    public string GrnNumber { get; set; } = string.Empty;
    public DateTime? GrnDate { get; set; }
    public decimal? GrnAmount { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public DateTime? PaymentDate { get; set; }
    public decimal? PaymentAmount { get; set; }
    public decimal? Damage { get; set; }
    public string Remarks { get; set; } = string.Empty;

    // Computed properties
    public bool IsDuplicateBillRef { get; set; } = false;
    public PaymentStatus PaymentStatus =>
        PaymentDate.HasValue && PaymentAmount.HasValue && PaymentAmount.Value > 0
            ? PaymentStatus.Paid
            : PaymentStatus.NotRecorded;

    public bool IsUnmatched => string.IsNullOrWhiteSpace(SalespersonId);

    public string LookupDisplay => $"{BillRefNo} - {PartyName} ({NetSales:C0}) [{PaymentStatus}]";
}
