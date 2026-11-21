namespace LedgerAndroid.Src.Models;

public sealed class Sale
{
    // Raw columns from workbook (A-Q, 17 columns)
    public string Month { get; init; } = string.Empty;
    public string SalespersonRaw { get; init; } = string.Empty; // Raw name from workbook
    public string SalespersonCanonical { get; init; } = string.Empty; // Resolved via AliasService
    public DateTime BillDate { get; init; }
    public string BillRefNo { get; init; } = string.Empty;
    public string PartyName { get; init; } = string.Empty;
    public decimal NetSales { get; init; }
    public decimal CrAdj { get; init; }
    public DeliveryStatus DeliveryStatus { get; init; }
    public GrnRequired GrnRequired { get; init; }
    public string GrnNumber { get; init; } = string.Empty;
    public DateTime? GrnDate { get; init; }
    public decimal? GrnAmount { get; init; }
    public string PoNumber { get; init; } = string.Empty;
    public DateTime? PaymentDate { get; init; }
    public decimal? PaymentAmount { get; init; }
    public decimal? Damage { get; init; }
    public string Remarks { get; init; } = string.Empty;

    // Computed properties
    public bool IsDuplicateBillRef { get; init; } = false;
    public PaymentStatus PaymentStatus =>
        PaymentDate.HasValue && PaymentAmount.HasValue && PaymentAmount.Value > 0
            ? PaymentStatus.Paid
            : PaymentStatus.NotRecorded;

    public bool IsUnmatched => string.IsNullOrWhiteSpace(SalespersonCanonical);
}

// Same structure as Sale, just a different period label
public sealed class SaleHistory : Sale
{
    // Inherits all properties from Sale
}