using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Services;

public sealed class PreloadedAnalyticsSnapshot
{
    public Totals SalesTotals { get; init; } = new();
    public Totals ReturnsTotals { get; init; } = new();
    public Totals AmendmentsTotals { get; init; } = new();
    public PaymentTotals PaymentTotals { get; init; } = new();
    public Totals CombinedSalesAndReturnsTotals { get; init; } = new();
    public PagedResult<SaleOrReturnItem> SalesAndReturnsPage1 { get; init; } = new();
}

public sealed class PreloadedDashboardSnapshot
{
    public required string Username { get; init; }
    public required Role Role { get; init; }
    public string? ScopedSalespersonId { get; init; }
    public long DataVersion { get; init; }
    public DateTime PreparedUtc { get; init; }
    public DateTime? LastSyncedUtc { get; init; }
    public bool ServerSynced { get; init; }
    public string? SyncStatusNote { get; init; }

    public IReadOnlyList<MonthOption> AvailableMonths { get; init; } = Array.Empty<MonthOption>();
    public DocumentOverviewSummary Overview { get; init; } = new();
    public PagedResult<SaleDocumentTrackingItem> PendingPage1 { get; init; } = new();
    public PagedResult<SaleDocumentTrackingItem> OldPendingPage1 { get; init; } = new();
    public IReadOnlyList<SalespersonSummaryCard> SalespersonSummaries { get; init; } = Array.Empty<SalespersonSummaryCard>();
    public PreloadedAnalyticsSnapshot Analytics { get; init; } = new();

    public bool DashboardConsumed { get; set; }
    public bool AnalyticsConsumed { get; set; }
}

public sealed record DashboardPreloadResult(
    bool Success,
    PreloadedDashboardSnapshot? Snapshot = null,
    string? ErrorMessage = null);

public interface IDashboardPreloadService
{
    PreloadedDashboardSnapshot? CurrentSnapshot { get; }

    Task<DashboardPreloadResult> PrepareAfterLoginAsync(
        User user,
        IProgress<(double Progress, string Status)>? progress = null,
        CancellationToken ct = default);

    bool TryConsumeAdminDashboard(
        string? username,
        string? salespersonFilterId,
        PeriodSelector period,
        long currentDataVersion,
        out PreloadedDashboardSnapshot? snapshot);

    bool TryConsumeSalespersonDashboard(
        string? username,
        string? salespersonId,
        PeriodSelector period,
        long currentDataVersion,
        out PreloadedDashboardSnapshot? snapshot);

    bool TryConsumeAnalytics(
        string? username,
        Role role,
        string? scopedSalespersonId,
        PeriodSelector period,
        long currentDataVersion,
        out PreloadedDashboardSnapshot? snapshot);

    void Invalidate();
}
