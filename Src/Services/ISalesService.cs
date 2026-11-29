namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;

public interface ISalesService
{
    long DataVersion { get; }

    // Sales (current period)
    Task<PagedResult<Sale>> GetSalesAsync(SalesFilter filter, CancellationToken ct = default);
    Task<PagedResult<SaleOrReturnItem>> GetSalesAndReturnsAsync(SalesFilter filter, CancellationToken ct = default);

    // Sales History (Sep 2024 - Oct 2025)
    Task<PagedResult<Sale>> GetSalesHistoryAsync(SalesFilter filter, CancellationToken ct = default);

    // Returns
    Task<PagedResult<Return>> GetReturnsAsync(ReturnFilter filter, CancellationToken ct = default);

    // Amendments
    Task<PagedResult<Amendment>> GetAmendmentsAsync(AmendmentFilter filter, CancellationToken ct = default);

    // Totals for visible rows
    Task<Totals> GetSalesTotalsAsync(SalesFilter filter, CancellationToken ct = default);
    Task<Totals> GetSalesAndReturnsTotalsAsync(SalesFilter filter, CancellationToken ct = default);
    Task<Totals> GetSalesHistoryTotalsAsync(SalesFilter filter, CancellationToken ct = default);
    Task<Totals> GetReturnsTotalsAsync(ReturnFilter filter, CancellationToken ct = default);
    Task<Totals> GetAmendmentsTotalsAsync(AmendmentFilter filter, CancellationToken ct = default);

    // Payment totals (Paid vs Not Recorded / Not Received)
    Task<PaymentTotals> GetPaymentTotalsAsync(SalesFilter filter, CancellationToken ct = default);

    // Salesperson summaries (grouped by salesperson ID with individual card metrics)
    Task<IReadOnlyList<SalespersonSummaryCard>> GetSalespersonSummariesAsync(SalesFilter filter, CancellationToken ct = default);

    // Distinct values for filter dropdowns
    Task<IReadOnlyList<string>> GetDistinctPartiesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<Party>> GetDistinctPartyListAsync(CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetDistinctSalespeopleAsync(CancellationToken ct = default); // Admin only
    Task<IReadOnlyList<MonthOption>> GetAvailableMonthsAsync(string? salespersonId = null, CancellationToken ct = default);

    // Data Entry operations
    Task<OperationResult> AddSaleAsync(Sale sale, CancellationToken ct = default);
    Task<OperationResult> UpdateSalePaymentStatusAsync(string billRefNo, PaymentStatus status, decimal paymentAmount, DateTime? paymentDate, CancellationToken ct = default);
    Task<OperationResult> UpdateSaleDocumentsAsync(
        string billRefNo,
        DateTime billDate,
        DeliveryStatus deliveryStatus,
        string? poNumber,
        string? grnNumber,
        DateTime? grnDate,
        decimal? grnAmount,
        CancellationToken ct = default);
    Task<OperationResult> AddReturnAsync(Return ret, CancellationToken ct = default);
    Task<OperationResult> AddAmendmentAsync(Amendment amendment, CancellationToken ct = default);
    Task<OperationResult> AddPartyAsync(Party party, CancellationToken ct = default);
    Task<OperationResult> AddSalespersonAsync(Salesperson salesperson, CancellationToken ct = default);
    Task<IReadOnlyList<Sale>> GetAllSalesForLookupAsync(CancellationToken ct = default);

    // First-priority PO / GRN tracking & Admin party rules
    Task<PartyRuleBook> GetPartyRuleBookAsync(CancellationToken ct = default);
    Task<OperationResult> UpdatePartyGroupRuleAsync(string groupKey, string displayName, DocumentRequirementMode mode, string? actingUsername = null, CancellationToken ct = default);
    Task<OperationResult> UpdatePartyLocationRuleAsync(string locationKey, string groupKey, string displayName, string? partyId, DocumentRequirementMode mode, string? actingUsername = null, CancellationToken ct = default);
    Task<OperationResult> UpdateSaleRuleAsync(string billRefNo, DateTime billDate, string partyName, DocumentRequirementMode mode, string? actingUsername = null, CancellationToken ct = default);
    Task<OperationResult> UpdateDefaultOtherPartiesModeAsync(DocumentRequirementMode? mode, string? actingUsername = null, CancellationToken ct = default);
    Task<OperationResult> RemoveLocationRuleAsync(string locationKey, string? actingUsername = null, CancellationToken ct = default);
    Task<OperationResult> RemoveSaleRuleAsync(string saleKey, string? actingUsername = null, CancellationToken ct = default);
    Task<IReadOnlyList<PartyGroupSummary>> GetDiscoveredPartyGroupsAsync(CancellationToken ct = default);
    Task<DocumentOverviewSummary> GetDocumentOverviewAsync(SalesFilter filter, CancellationToken ct = default);
    Task<PagedResult<SaleDocumentTrackingItem>> GetDocumentTrackingItemsAsync(
        SalesFilter filter,
        string? partyGroupKey = null,
        DocumentCollectionFilter? collectionFilter = null,
        bool? olderThanOneMonth = null,
        CancellationToken ct = default);
    Task<IReadOnlyList<SaleDocumentTrackingItem>> GetDocumentItemsForPartyAsync(
        string? partyId,
        string? partyName,
        string? salespersonId = null,
        CancellationToken ct = default);

    // Refresh data from central Google Drive hub / local fallback, or upload workbook
    Task<RefreshResult> RefreshAsync(CancellationToken ct = default);
    Task<RefreshResult> UploadWorkbookAsync(Stream excelStream, string fileName, bool mergeWithExisting = true, CancellationToken ct = default);
    Task<RefreshResult> RestoreBundledWorkbookAsync(CancellationToken ct = default);

    // Duplicate cleanup & Admin retention policy (>= 1 month; compress or delete older data)
    Task<DataRetentionPolicy> GetRetentionPolicyAsync(CancellationToken ct = default);
    Task<OperationResult> UpdateRetentionPolicyAsync(
        int retentionMonths,
        DataRetentionAction action,
        bool removeDuplicatesOnMerge,
        string? actingUsername = null,
        CancellationToken ct = default);
    Task<RetentionExecutionResult> RunDeduplicationAndRetentionAsync(bool syncToCloud = true, CancellationToken ct = default);
    Task<RetentionArchiveSummary> GetRetentionArchiveSummaryAsync(CancellationToken ct = default);
    Task<ReportExportResult> ExportCompressedArchiveAsync(CancellationToken ct = default);
    Task<LedgerDateBounds> GetLedgerDateBoundsAsync(string? salespersonId = null, CancellationToken ct = default);
    Task<LedgerExportSnapshot> GetLedgerExportSnapshotAsync(SalesFilter filter, CancellationToken ct = default);
    Task<OperationResult> DeleteCompressedArchiveAsync(CancellationToken ct = default);

    // Compressed Bill / GRN / PO / Receipt / Return / Amendment images
    Task<OperationResult> SaveBillImagesAsync(
        string billRefNo,
        DateTime billDate,
        string recordKind,
        IReadOnlyList<StagedBillImage> stagedImages,
        string? partyId = null,
        string? partyName = null,
        string? salespersonId = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<BillImageAttachment>> GetBillImagesForRecordAsync(
        string billRefNo,
        DateTime billDate,
        string? recordKind = null,
        bool allowRemoteRefresh = true,
        CancellationToken ct = default);

    Task<BillImageOpenResult> OpenAndDecompressBillImageAsync(
        BillImageAttachment image,
        CancellationToken ct = default);

    Task<OperationResult> DeleteBillImageAsync(
        BillImageAttachment image,
        CancellationToken ct = default);
}

public enum DocumentCollectionFilter
{
    AllRequired,
    PendingDelivered,
    AwaitingDelivery,
    Received,
    AllUncollected
}

public sealed record SaleDocumentTrackingItem(
    Sale SaleItem,
    DocumentRequirementMode RequirementMode,
    PartyRuleScope RuleScope,
    string PartyGroupKey,
    string PartyGroupDisplayName,
    string LocationKey,
    string LocationDisplay,
    bool IsDelivered,
    bool HasPo,
    bool HasGrn,
    bool IsCollected,
    string SalespersonDisplay,
    string MissingSummary,
    bool IsOlderThanOneMonth = false,
    int AgeDays = 0)
{
    public string RequirementLabel => RequirementMode.ToDisplayLabel();
    public bool NeedsCollection => RequirementMode != DocumentRequirementMode.NotRequired && !IsCollected;
    public string AgeLabel => IsOlderThanOneMonth ? $"{AgeDays}d old (> 1 mo)" : $"{AgeDays}d";
    public string CollectionStateLabel => IsCollected
        ? (RequirementMode == DocumentRequirementMode.PoAndGrnRequired ? "PO & GRN Received" : "GRN Received")
        : (!IsDelivered ? "Awaiting Delivery" : MissingSummary);
}

public sealed record PartyPendingSummary(
    string GroupKey,
    string DisplayName,
    int PendingCount,
    decimal PendingAmount,
    DocumentRequirementMode DominantMode);

public sealed record PartyGroupSummary(
    string GroupKey,
    string DisplayName,
    DocumentRequirementMode ActiveMode,
    bool IsExplicitRule,
    int TotalBillsCount,
    int BranchCount,
    IReadOnlyList<string> SampleBranches);

public sealed class DocumentOverviewSummary
{
    public int RequiredBillsCount { get; init; }
    public decimal RequiredBillsAmount { get; init; }
    public int BothCollectedCount { get; init; }
    public decimal BothCollectedAmount { get; init; }
    public int GrnReceivedCount { get; init; }
    public decimal GrnReceivedAmount { get; init; }
    public int PoReceivedCount { get; init; }
    public decimal PoReceivedAmount { get; init; }
    public int PendingDeliveredCount { get; init; }
    public decimal PendingDeliveredAmount { get; init; }
    public int AwaitingDeliveryCount { get; init; }
    public decimal AwaitingDeliveryAmount { get; init; }
    public int OldPendingCount { get; init; }
    public decimal OldPendingAmount { get; init; }
    public List<PartyPendingSummary> PendingParties { get; init; } = new();
    public List<PartyPendingSummary> OldPendingParties { get; init; } = new();
}

public sealed record SaleOrReturnItem(DateTime BillDate, decimal NetSales, string PartyName, string BillRefNo, Sale? SaleItem = null, Return? ReturnItem = null);

public sealed class SalesFilter
{
    public string? SearchText { get; init; }
    public DateTime? DateFrom { get; init; }
    public DateTime? DateTo { get; init; }
    public string? PartyName { get; init; }
    public string? PartyId { get; init; }
    public DeliveryStatus? DeliveryStatus { get; init; }
    public PaymentStatus? PaymentStatus { get; init; } // Paid vs NotRecorded
    public string? SalespersonId { get; init; } // Filter by salesperson ID (e.g. "SMN00001")
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
    public string? SortColumn { get; init; }
    public bool SortAscending { get; init; } = true;
    public DateTime? FromDate { get; internal set; }
    public DateTime? ToDate { get; internal set; }
}

public sealed class ReturnFilter
{
    public string? SearchText { get; init; }
    public DateTime? DateFrom { get; init; }
    public DateTime? DateTo { get; init; }
    public string? PartyName { get; init; }
    public string? PartyId { get; init; }
    public string? SalespersonId { get; init; } // Filter by salesperson ID
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
    public string? SortColumn { get; init; }
    public bool SortAscending { get; init; } = true;
    public DateTime? FromDate { get; internal set; }
    public DateTime? ToDate { get; internal set; }
}

public sealed class AmendmentFilter
{
    public string? SearchText { get; init; }
    public DateTime? DateFrom { get; init; }
    public DateTime? DateTo { get; init; }
    public string? PartyName { get; init; }
    public string? PartyId { get; init; }
    public string? SalespersonId { get; init; } // Filter by salesperson ID (matched to salesperson's bills)
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
    public string? SortColumn { get; init; }
    public bool SortAscending { get; init; } = true;
    public DateTime? FromDate { get; internal set; }
    public DateTime? ToDate { get; internal set; }
}

public sealed class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = Array.Empty<T>();
    public int TotalCount { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalPages => PageSize > 0 ? (int)Math.Ceiling((double)TotalCount / PageSize) : 0;
    public bool HasNextPage => Page < TotalPages;
    public bool HasPreviousPage => Page > 1;
}

public sealed class Totals
{
    public int BillCount { get; init; }
    public decimal NetSalesSum { get; init; }
}

public sealed class PaymentTotals
{
    public int PaidCount { get; init; }
    public decimal PaidAmount { get; init; }
    public int NotReceivedCount { get; init; }
    public decimal NotReceivedAmount { get; init; }
}

public sealed class RefreshResult
{
    public bool Success { get; init; }
    public string? ErrorMessage { get; init; }
    public DateTime RefreshedAt { get; init; }
    public int SalesCount { get; init; }
    public int HistoryCount { get; init; }
    public int ReturnsCount { get; init; }
    public int AmendmentsCount { get; init; }
    public bool WasMerged { get; init; }
    public int AddedSalesCount { get; init; }
    public int UpdatedSalesCount { get; init; }
    public int PreservedSalesCount { get; init; }
    public int AddedReturnsCount { get; init; }
    public int UpdatedReturnsCount { get; init; }
    public int AddedAmendmentsCount { get; init; }
    public int UpdatedAmendmentsCount { get; init; }
    public int DuplicatesRemovedCount { get; init; }
    public int RetentionAffectedCount { get; init; }
    public string? RetentionSummaryNote { get; init; }
}
