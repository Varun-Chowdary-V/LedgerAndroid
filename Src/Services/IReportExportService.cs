using LedgerAndroid.Src.Models;

namespace LedgerAndroid.Src.Services;

public sealed class ReportExportResult
{
    public bool Success { get; init; }
    public string? FilePath { get; init; }
    public string? FileName { get; init; }
    public string? Message { get; init; }
    public string? ErrorMessage { get; init; }
}

public interface IReportExportService
{
    Task<ReportExportResult> ExportPendingDocumentsReportAsync(
        string periodDescription,
        string? salespersonLabel,
        DocumentOverviewSummary overview,
        IReadOnlyList<SaleDocumentTrackingItem> oldPendingItems,
        IReadOnlyList<SaleDocumentTrackingItem> allUncollectedItems,
        CancellationToken ct = default);

    Task<ReportExportResult> ExportAnalyticsReportAsync(
        string headerTitle,
        string periodDescription,
        decimal netSalesAmount,
        decimal grossSalesAmount,
        int salesCount,
        decimal returnsAmount,
        int returnsCount,
        decimal amendmentsAmount,
        int amendmentsCount,
        decimal paidAmount,
        int paidCount,
        decimal notReceivedAmount,
        int notReceivedCount,
        IReadOnlyList<SalespersonSummaryCard> salespersonCards,
        CancellationToken ct = default);

    Task<ReportExportResult> ExportSalesLedgerReportAsync(
        DateTime? fromDate,
        DateTime? toDate,
        string? salespersonLabel,
        LedgerExportSnapshot snapshot,
        IReadOnlyList<SalespersonSummaryCard>? salespersonCards = null,
        CancellationToken ct = default);

    Task<ReportExportResult> ExportWorkbookArchiveAsync(byte[] xlsxBytes, string fileNamePrefix, CancellationToken ct = default);

    Task<OperationResult> OpenOrShareFileAsync(string filePath);
}
