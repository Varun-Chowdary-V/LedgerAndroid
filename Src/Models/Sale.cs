using LedgerAndroid.Src.Utility;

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

    public bool HasGrnRecorded =>
        !string.IsNullOrWhiteSpace(GrnNumber) ||
        (GrnDate.HasValue && GrnAmount.HasValue && GrnAmount.Value > 0);

    public bool HasDirectPaymentRecorded =>
        PaymentDate.HasValue && PaymentAmount.HasValue && PaymentAmount.Value > 0;

    /// <summary>
    /// GRN status IS payment status: Paid once GRN is received (or direct Payment Date + Amount recorded for non-GRN bills).
    /// </summary>
    public PaymentStatus PaymentStatus =>
        HasGrnRecorded || HasDirectPaymentRecorded
            ? PaymentStatus.Paid
            : PaymentStatus.NotRecorded;

    public string PaymentStatusSummary =>
        HasGrnRecorded
            ? (!string.IsNullOrWhiteSpace(GrnNumber) ? $"Paid (GRN {GrnNumber})" : "Paid (GRN)")
            : (HasDirectPaymentRecorded ? "Paid (Direct)" : "Pending");

    public bool IsUnmatched => string.IsNullOrWhiteSpace(SalespersonId);

    public string LookupDisplay => $"{BillRefNo} - {PartyName} ({CurrencyFormatter.Format(NetSales)}) [{PaymentStatusSummary}]";
}
