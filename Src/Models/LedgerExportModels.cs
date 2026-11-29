using LedgerAndroid.Src.Services;

namespace LedgerAndroid.Src.Models;

public sealed record LedgerDateBounds(DateTime? MinDate, DateTime? MaxDate)
{
    public bool HasRecords => MinDate.HasValue && MaxDate.HasValue;
}

public sealed class LedgerExportSnapshot
{
    public IReadOnlyList<SaleDocumentTrackingItem> SalesItems { get; init; } = Array.Empty<SaleDocumentTrackingItem>();
    public IReadOnlyList<Return> Returns { get; init; } = Array.Empty<Return>();
    public IReadOnlyList<Amendment> Amendments { get; init; } = Array.Empty<Amendment>();
    public Totals SalesTotals { get; init; } = new();
    public Totals ReturnsTotals { get; init; } = new();
    public Totals AmendmentsTotals { get; init; } = new();
    public PaymentTotals PaymentTotals { get; init; } = new();
    public DocumentOverviewSummary DocumentOverview { get; init; } = new();
}

public sealed record ExportReportOptions(
    DateTime FromDate,
    DateTime ToDate,
    bool FullLedgerData,
    bool IncludeAllSalespeople);
