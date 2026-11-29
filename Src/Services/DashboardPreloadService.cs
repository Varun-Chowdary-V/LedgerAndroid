using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Services;

/// <summary>
/// Runs right after login on the Welcome screen to fetch fresh server data (when Cloud Hub is active)
/// and pre-compute dashboard + analytics summaries off the UI thread so dashboards open instantaneously.
/// </summary>
public sealed class DashboardPreloadService : IDashboardPreloadService
{
    private static readonly TimeSpan ServerSyncTimeout = TimeSpan.FromSeconds(22);
    private static readonly TimeSpan SnapshotTtl = TimeSpan.FromMinutes(3);

    private readonly ISalesService _salesService;
    private readonly IAuthService _authService;
    private readonly IAliasService _aliasService;
    private readonly ICloudHubService _cloudHub;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private PreloadedDashboardSnapshot? _snapshot;

    public DashboardPreloadService(
        ISalesService salesService,
        IAuthService authService,
        IAliasService aliasService,
        ICloudHubService cloudHub)
    {
        _salesService = salesService;
        _authService = authService;
        _aliasService = aliasService;
        _cloudHub = cloudHub;
    }

    public PreloadedDashboardSnapshot? CurrentSnapshot => _snapshot;

    public void Invalidate()
    {
        _snapshot = null;
    }

    public async Task<DashboardPreloadResult> PrepareAfterLoginAsync(
        User user,
        IProgress<(double Progress, string Status)>? progress = null,
        CancellationToken ct = default)
    {
        if (user == null || string.IsNullOrWhiteSpace(user.Username))
            return new DashboardPreloadResult(false, ErrorMessage: "No signed-in user session found.");

        await _gate.WaitAsync(ct);
        try
        {
            _snapshot = null;

            var scopedSpId = user.Role == Role.Salesperson
                ? IdGenerator.NormalizeSalespersonId(user.LinkedSalespersonId)
                : null;

            if (user.Role == Role.Salesperson && string.IsNullOrEmpty(scopedSpId))
                scopedSpId = user.LinkedSalespersonId?.Trim().ToUpperInvariant();

            bool serverSynced = false;
            DateTime? lastSyncedUtc = null;
            string? syncNote = null;

            // Step 1: Fetch fresh server data (or warm local register cache off the UI thread).
            if (_cloudHub.IsConfigured)
            {
                progress?.Report((0.15, "Connecting to server and syncing latest records..."));
                try
                {
                    using var syncCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    syncCts.CancelAfter(ServerSyncTimeout);

                    var refreshTask = Task.Run(() => _salesService.RefreshAsync(syncCts.Token), syncCts.Token);
                    var authSyncTask = Task.Run(() => _authService.SyncWithCloudAsync(syncCts.Token), syncCts.Token);

                    await Task.WhenAll(refreshTask, authSyncTask);
                    var refreshResult = await refreshTask;

                    if (refreshResult.Success)
                    {
                        serverSynced = true;
                        lastSyncedUtc = refreshResult.RefreshedAt;
                        syncNote = "Synced latest server records";
                    }
                    else
                    {
                        syncNote = "Loaded saved ledger (server sync unavailable)";
                        Logger.Warning($"Post-login server sync fallback: {refreshResult.ErrorMessage}");
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    syncNote = "Server slow — loaded saved ledger";
                    Logger.Warning("Post-login server sync timed out; falling back to local cache.");
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    syncNote = "Offline mode — loaded saved ledger";
                    Logger.Warning($"Post-login server sync failed; falling back to local cache: {ex.Message}");
                }

                // Ensure workbook cache is loaded in memory even if server sync failed/timed out.
                progress?.Report((0.45, "Verifying local ledger cache..."));
                var warmMonths = await Task.Run(() => _salesService.GetAvailableMonthsAsync(scopedSpId, ct), ct);
                if (warmMonths == null)
                    return new DashboardPreloadResult(false, ErrorMessage: "Could not load ledger records.");
            }
            else
            {
                progress?.Report((0.25, "Loading sales & collections ledger..."));
                await Task.Run(() => _salesService.GetAvailableMonthsAsync(scopedSpId, ct), ct);
                syncNote = "Bundled / local ledger ready";
            }

            // Step 2: Pre-compute Dashboard & Analytics datasets in parallel off the UI thread.
            progress?.Report((0.65, "Preparing PO / GRN status & party summary..."));

            var snapshot = await Task.Run(async () =>
            {
                var allSalesFilter = new SalesFilter { SalespersonId = scopedSpId };
                var returnFilter = new ReturnFilter { SalespersonId = scopedSpId };
                var amendmentFilter = new AmendmentFilter { SalespersonId = scopedSpId };

                var pendingPageFilter = new SalesFilter
                {
                    SalespersonId = scopedSpId,
                    Page = 1,
                    PageSize = 10
                };
                var oldPendingPageFilter = new SalesFilter
                {
                    SalespersonId = scopedSpId,
                    Page = 1,
                    PageSize = 10
                };
                var txPageFilter = new SalesFilter
                {
                    SalespersonId = scopedSpId,
                    Page = 1,
                    PageSize = 10
                };

                var monthsTask = _salesService.GetAvailableMonthsAsync(scopedSpId, ct);
                var overviewTask = _salesService.GetDocumentOverviewAsync(allSalesFilter, ct);
                var pendingTask = _salesService.GetDocumentTrackingItemsAsync(
                    pendingPageFilter,
                    partyGroupKey: null,
                    collectionFilter: DocumentCollectionFilter.PendingDelivered,
                    olderThanOneMonth: null,
                    ct: ct);
                var oldPendingTask = _salesService.GetDocumentTrackingItemsAsync(
                    oldPendingPageFilter,
                    partyGroupKey: null,
                    collectionFilter: DocumentCollectionFilter.AllUncollected,
                    olderThanOneMonth: true,
                    ct: ct);
                var summariesTask = user.Role == Role.Admin
                    ? _salesService.GetSalespersonSummariesAsync(new SalesFilter(), ct)
                    : Task.FromResult<IReadOnlyList<SalespersonSummaryCard>>(Array.Empty<SalespersonSummaryCard>());

                var salesTotalsTask = _salesService.GetSalesTotalsAsync(allSalesFilter, ct);
                var returnsTotalsTask = _salesService.GetReturnsTotalsAsync(returnFilter, ct);
                var amendmentsTotalsTask = _salesService.GetAmendmentsTotalsAsync(amendmentFilter, ct);
                var paymentTotalsTask = _salesService.GetPaymentTotalsAsync(allSalesFilter, ct);
                var combinedTotalsTask = _salesService.GetSalesAndReturnsTotalsAsync(txPageFilter, ct);
                var txPageTask = _salesService.GetSalesAndReturnsAsync(txPageFilter, ct);

                await Task.WhenAll(
                    monthsTask,
                    overviewTask,
                    pendingTask,
                    oldPendingTask,
                    summariesTask,
                    salesTotalsTask,
                    returnsTotalsTask,
                    amendmentsTotalsTask,
                    paymentTotalsTask,
                    combinedTotalsTask,
                    txPageTask);

                progress?.Report((0.88, "Preparing salesperson list & analytics..."));

                var summaries = await summariesTask;
                if (user.Role == Role.Admin && summaries.Count > 0)
                {
                    foreach (var card in summaries)
                    {
                        var normalizedId = IdGenerator.NormalizeSalespersonId(card.Id);
                        if (string.IsNullOrEmpty(normalizedId))
                            continue;

                        if (_aliasService.GetSalespersonById(normalizedId) == null)
                        {
                            _aliasService.AddSalesperson(new Salesperson
                            {
                                Id = normalizedId,
                                DisplayName = string.IsNullOrWhiteSpace(card.DisplayName) ? normalizedId : card.DisplayName
                            });
                        }
                    }

                    await _authService.EnsureSalespersonAccountsAsync(_aliasService.GetAllSalespeople(), ct);
                }

                return new PreloadedDashboardSnapshot
                {
                    Username = user.Username.Trim(),
                    Role = user.Role,
                    ScopedSalespersonId = scopedSpId,
                    DataVersion = _salesService.DataVersion,
                    PreparedUtc = DateTime.UtcNow,
                    LastSyncedUtc = lastSyncedUtc,
                    ServerSynced = serverSynced,
                    SyncStatusNote = syncNote,
                    AvailableMonths = await monthsTask,
                    Overview = await overviewTask,
                    PendingPage1 = await pendingTask,
                    OldPendingPage1 = await oldPendingTask,
                    SalespersonSummaries = summaries,
                    Analytics = new PreloadedAnalyticsSnapshot
                    {
                        SalesTotals = await salesTotalsTask,
                        ReturnsTotals = await returnsTotalsTask,
                        AmendmentsTotals = await amendmentsTotalsTask,
                        PaymentTotals = await paymentTotalsTask,
                        CombinedSalesAndReturnsTotals = await combinedTotalsTask,
                        SalesAndReturnsPage1 = await txPageTask
                    }
                };
            }, ct);

            _snapshot = snapshot;
            progress?.Report((1.0, "Dashboard ready!"));
            return new DashboardPreloadResult(true, snapshot);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error("Post-login dashboard preload failed", ex);
            return new DashboardPreloadResult(false, ErrorMessage: ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public bool TryConsumeAdminDashboard(
        string? username,
        string? salespersonFilterId,
        PeriodSelector period,
        long currentDataVersion,
        out PreloadedDashboardSnapshot? snapshot)
    {
        snapshot = null;
        if (!string.IsNullOrWhiteSpace(salespersonFilterId) || !period.IsAllTimeMode)
            return false;

        var candidate = _snapshot;
        if (!IsValidCandidate(candidate, username, Role.Admin, scopedSalespersonId: null, currentDataVersion))
            return false;

        if (candidate!.DashboardConsumed)
            return false;

        candidate.DashboardConsumed = true;
        snapshot = candidate;
        return true;
    }

    public bool TryConsumeSalespersonDashboard(
        string? username,
        string? salespersonId,
        PeriodSelector period,
        long currentDataVersion,
        out PreloadedDashboardSnapshot? snapshot)
    {
        snapshot = null;
        if (!period.IsAllTimeMode)
            return false;

        var candidate = _snapshot;
        if (!IsValidCandidate(candidate, username, Role.Salesperson, salespersonId, currentDataVersion))
            return false;

        if (candidate!.DashboardConsumed)
            return false;

        candidate.DashboardConsumed = true;
        snapshot = candidate;
        return true;
    }

    public bool TryConsumeAnalytics(
        string? username,
        Role role,
        string? scopedSalespersonId,
        PeriodSelector period,
        long currentDataVersion,
        out PreloadedDashboardSnapshot? snapshot)
    {
        snapshot = null;
        if (!period.IsAllTimeMode)
            return false;

        var candidate = _snapshot;
        if (!IsValidCandidate(candidate, username, role, scopedSalespersonId, currentDataVersion))
            return false;

        if (candidate!.AnalyticsConsumed)
            return false;

        candidate.AnalyticsConsumed = true;
        snapshot = candidate;
        return true;
    }

    private static bool IsValidCandidate(
        PreloadedDashboardSnapshot? candidate,
        string? username,
        Role expectedRole,
        string? scopedSalespersonId,
        long currentDataVersion)
    {
        if (candidate == null ||
            string.IsNullOrWhiteSpace(username) ||
            candidate.Role != expectedRole ||
            candidate.DataVersion != currentDataVersion ||
            (DateTime.UtcNow - candidate.PreparedUtc) > SnapshotTtl)
        {
            return false;
        }

        if (!candidate.Username.Equals(username.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        var expectedSp = string.IsNullOrWhiteSpace(scopedSalespersonId) ? null : scopedSalespersonId.Trim();
        var actualSp = string.IsNullOrWhiteSpace(candidate.ScopedSalespersonId) ? null : candidate.ScopedSalespersonId.Trim();
        return string.Equals(expectedSp, actualSp, StringComparison.OrdinalIgnoreCase);
    }
}
