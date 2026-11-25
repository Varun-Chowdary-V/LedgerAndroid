namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;

public interface ISalesService
{
    // Sales (current period)
    Task<PagedResult<Sale>> GetSalesAsync(SalesFilter filter, CancellationToken ct = default);

    // Sales History (Sep 2024 - Oct 2025)
    Task<PagedResult<Sale>> GetSalesHistoryAsync(SalesFilter filter, CancellationToken ct = default);

    // Returns
    Task<PagedResult<Return>> GetReturnsAsync(ReturnFilter filter, CancellationToken ct = default);

    // Amendments
    Task<PagedResult<Amendment>> GetAmendmentsAsync(AmendmentFilter filter, CancellationToken ct = default);

    // Totals for visible rows
    Task<Totals> GetSalesTotalsAsync(SalesFilter filter, CancellationToken ct = default);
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
    Task<OperationResult> AddReturnAsync(Return ret, CancellationToken ct = default);
    Task<OperationResult> AddAmendmentAsync(Amendment amendment, CancellationToken ct = default);
    Task<OperationResult> AddPartyAsync(Party party, CancellationToken ct = default);
    Task<IReadOnlyList<Sale>> GetAllSalesForLookupAsync(CancellationToken ct = default);

    // Refresh data from mailbox
    Task<RefreshResult> RefreshAsync(CancellationToken ct = default);
}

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
}
