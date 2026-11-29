namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed class SalesService : ISalesService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IMailService _mailService;
    private readonly IWorkbookParser _parser;
    private readonly IWorkbookValidator _validator;
    private readonly ICacheService _cacheService;
    private readonly IAliasService _aliasService;
    private readonly ICloudHubService? _cloudHub;
    private readonly IReportExportService? _reportExport;
    private readonly ISessionService? _sessionService;
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private readonly SemaphoreSlim _workbookLoadGate = new(1, 1);
    private readonly SemaphoreSlim _imagesGate = new(1, 1);
    private readonly object _workbookListLock = new();
    private static readonly TimeSpan BackgroundMetadataSyncCooldown = TimeSpan.FromMinutes(2);
    private long _dataVersion = 1;
    private readonly string _cloudBaseCachePath;
    private readonly string _pendingDeltasPath;
    private readonly string _customPartiesPath;
    private readonly string _customSalespeoplePath;
    private readonly string _partyRulesPath;
    private readonly string _retentionPolicyPath;
    private readonly string _retentionArchivePath;
    private readonly string _retentionArchiveSummaryPath;
    private readonly string _billImagesIndexPath;
    private readonly string _billImagesCacheDir;
    private Workbook? _cachedWorkbook;
    private PartyRuleBook? _partyRuleBook;
    private DataRetentionPolicy? _retentionPolicy;
    private List<BillImageAttachment>? _billImagesIndex;
    private DateTime _lastImagesIndexSyncUtc = DateTime.MinValue;
    private DateTime _lastPartyRulesPullAttemptUtc = DateTime.MinValue;
    private int _partyRulesBackgroundSyncRunning;
    private DateTime _lastRetentionPullAttemptUtc = DateTime.MinValue;
    private int _retentionBackgroundSyncRunning;
    private DateTime _lastArchivePullAttemptUtc = DateTime.MinValue;
    private readonly List<Party> _customParties = new();
    private bool _customMetadataLoaded;

    public SalesService(
        IMailService mailService,
        IWorkbookParser parser,
        IWorkbookValidator validator,
        ICacheService cacheService,
        IAliasService aliasService,
        ICloudHubService? cloudHub = null,
        IReportExportService? reportExport = null,
        ISessionService? sessionService = null)
    {
        _mailService = mailService;
        _parser = parser;
        _validator = validator;
        _cacheService = cacheService;
        _aliasService = aliasService;
        _cloudHub = cloudHub;
        _reportExport = reportExport;
        _sessionService = sessionService;

        var appData = FileSystem.AppDataDirectory;
        _cloudBaseCachePath = Path.Combine(appData, Constants.CloudBaseWorkbookCacheFileName);
        _pendingDeltasPath = Path.Combine(appData, Constants.PendingDeltasFileName);
        _customPartiesPath = Path.Combine(appData, Constants.CustomPartiesFileName);
        _customSalespeoplePath = Path.Combine(appData, Constants.CustomSalespeopleFileName);
        _partyRulesPath = Path.Combine(appData, Constants.PartyRulesFileName);
        _retentionPolicyPath = Path.Combine(appData, Constants.RetentionPolicyFileName);
        _retentionArchivePath = Path.Combine(appData, Constants.RetentionArchiveFileName);
        _retentionArchiveSummaryPath = Path.Combine(appData, Constants.RetentionArchiveSummaryFileName);
        _billImagesIndexPath = Path.Combine(appData, Constants.BillImagesIndexFileName);
        _billImagesCacheDir = Path.Combine(appData, Constants.BillImagesCacheDirName);
    }

    public long DataVersion => Interlocked.Read(ref _dataVersion);

    private void BumpDataVersion() => Interlocked.Increment(ref _dataVersion);

    private Workbook CreateWorkbookSnapshotLocked(Workbook source)
    {
        lock (_workbookListLock)
        {
            return new Workbook
            {
                Sales = source.Sales != null ? new List<Sale>(source.Sales) : new List<Sale>(),
                SalesHistory = source.SalesHistory != null ? new List<Sale>(source.SalesHistory) : new List<Sale>(),
                Returns = source.Returns != null ? new List<Return>(source.Returns) : new List<Return>(),
                Amendments = source.Amendments != null ? new List<Amendment>(source.Amendments) : new List<Amendment>(),
                LoadedAt = source.LoadedAt,
                IsValid = source.IsValid,
                ValidationError = source.ValidationError
            };
        }
    }

    private IReadOnlyList<Party> SnapshotCustomParties()
    {
        lock (_workbookListLock)
            return _customParties.Count == 0 ? Array.Empty<Party>() : _customParties.ToArray();
    }

    private Task<T> RunWorkbookQueryAsync<T>(Func<Workbook, T> query, CancellationToken ct)
        => RunWorkbookQueryAsync((wb, _) => query(wb), ct);

    private async Task<T> RunWorkbookQueryAsync<T>(Func<Workbook, IReadOnlyList<Party>, T> query, CancellationToken ct)
    {
        var wb = await GetWorkbookAsync(ct).ConfigureAwait(false);
        var snapshot = CreateWorkbookSnapshotLocked(wb);
        var parties = SnapshotCustomParties();
        return await Task.Run(() => query(snapshot, parties), ct).ConfigureAwait(false);
    }

    private async Task<Workbook> GetWorkbookAsync(CancellationToken ct)
    {
        await EnsureCustomMetadataLoadedAsync(ct);

        var cached = _cachedWorkbook;
        if (cached != null)
            return cached;

        await _workbookLoadGate.WaitAsync(ct);
        try
        {
            if (_cachedWorkbook != null)
                return _cachedWorkbook;

            _cachedWorkbook = await _cacheService.LoadAsync(ct);
            if (_cachedWorkbook != null)
            {
                EnsureIds(_cachedWorkbook);
                return _cachedWorkbook;
            }

            // Initial fetch if cache is empty
            var refreshResult = await RefreshAsync(ct);
            if (_cachedWorkbook != null)
                return _cachedWorkbook;

            return new Workbook { IsValid = false, ValidationError = refreshResult.ErrorMessage ?? "No data available" };
        }
        finally
        {
            _workbookLoadGate.Release();
        }
    }

    /// <summary>Ensures valid SMN SalespersonIds and deterministic PartyIds for all records in the workbook.</summary>
    private static void EnsureIds(Workbook wb)
    {
        foreach (var sale in wb.Sales)
        {
            var validSpId = IdGenerator.NormalizeSalespersonId(sale.SalespersonId);
            sale.SalespersonId = !string.IsNullOrEmpty(validSpId)
                ? validSpId
                : IdGenerator.ExtractSalespersonId(sale.SalespersonRaw);

            if (string.IsNullOrWhiteSpace(sale.PartyId))
                sale.PartyId = IdGenerator.GeneratePartyId(sale.PartyName);
        }

        foreach (var sale in wb.SalesHistory)
        {
            var validSpId = IdGenerator.NormalizeSalespersonId(sale.SalespersonId);
            sale.SalespersonId = !string.IsNullOrEmpty(validSpId)
                ? validSpId
                : IdGenerator.ExtractSalespersonId(sale.SalespersonRaw);

            if (string.IsNullOrWhiteSpace(sale.PartyId))
                sale.PartyId = IdGenerator.GeneratePartyId(sale.PartyName);
        }

        foreach (var ret in wb.Returns)
        {
            if (ret.NetSales > 0)
                ret.NetSales = -ret.NetSales;

            var validSpId = IdGenerator.NormalizeSalespersonId(ret.SalespersonId);
            ret.SalespersonId = !string.IsNullOrEmpty(validSpId)
                ? validSpId
                : IdGenerator.ExtractSalespersonId(ret.SalespersonRaw);

            if (string.IsNullOrWhiteSpace(ret.PartyId))
                ret.PartyId = IdGenerator.GeneratePartyId(ret.PartyName);
        }

        foreach (var amd in wb.Amendments)
        {
            if (string.IsNullOrWhiteSpace(amd.PartyId))
                amd.PartyId = IdGenerator.GeneratePartyId(amd.PartyName);
        }
    }

    public Task<PagedResult<Sale>> GetSalesAsync(SalesFilter filter, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb => Paginate(ApplySalesFilters(wb.Sales, filter), filter.Page, filter.PageSize), ct);

    public Task<PagedResult<SaleOrReturnItem>> GetSalesAndReturnsAsync(SalesFilter filter, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb =>
        {
            var sales = ApplySalesFilters(wb.Sales, filter)
                .Select(s => new SaleOrReturnItem(s.BillDate, s.NetSales, s.PartyName, s.BillRefNo, SaleItem: s));

            var includeReturns = !filter.PaymentStatus.HasValue && !filter.DeliveryStatus.HasValue;
            var merged = includeReturns
                ? sales.Concat(ApplyReturnFilters(wb.Returns, MapToReturnFilter(filter))
                    .Select(r => new SaleOrReturnItem(r.BillDate, -Math.Abs(r.NetSales), r.PartyName, r.BillRefNo, ReturnItem: r)))
                : sales;

            var sorted = ApplyCombinedOrdering(merged, filter.SortColumn, filter.SortAscending);
            return Paginate(sorted, filter.Page, filter.PageSize);
        }, ct);

    public Task<Totals> GetSalesAndReturnsTotalsAsync(SalesFilter filter, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb =>
        {
            var filteredSales = ApplySalesFilters(wb.Sales, filter).ToList();
            var includeReturns = !filter.PaymentStatus.HasValue && !filter.DeliveryStatus.HasValue;
            var filteredReturns = includeReturns
                ? ApplyReturnFilters(wb.Returns, MapToReturnFilter(filter)).ToList()
                : new List<Return>();

            return new Totals
            {
                BillCount = filteredSales.Count + filteredReturns.Count,
                NetSalesSum = filteredSales.Sum(s => s.NetSales) + filteredReturns.Sum(r => r.NetSales)
            };
        }, ct);

    private static ReturnFilter MapToReturnFilter(SalesFilter filter) => new()
    {
        SearchText = filter.SearchText,
        DateFrom = filter.DateFrom,
        DateTo = filter.DateTo,
        PartyName = filter.PartyName,
        PartyId = filter.PartyId,
        SalespersonId = filter.SalespersonId,
        SortColumn = filter.SortColumn,
        SortAscending = filter.SortAscending
    };

    private static IEnumerable<SaleOrReturnItem> ApplyCombinedOrdering(
        IEnumerable<SaleOrReturnItem> items,
        string? sortColumn,
        bool ascending)
    {
        if (string.IsNullOrWhiteSpace(sortColumn))
            return items.OrderByDescending(i => i.BillDate);

        return sortColumn.ToLowerInvariant() switch
        {
            "billdate" => ascending ? items.OrderBy(i => i.BillDate) : items.OrderByDescending(i => i.BillDate),
            "netsales" => ascending ? items.OrderBy(i => i.NetSales) : items.OrderByDescending(i => i.NetSales),
            "partyname" => ascending ? items.OrderBy(i => i.PartyName) : items.OrderByDescending(i => i.PartyName),
            "billrefno" => ascending ? items.OrderBy(i => i.BillRefNo) : items.OrderByDescending(i => i.BillRefNo),
            _ => items.OrderByDescending(i => i.BillDate)
        };
    }

    public Task<PagedResult<Sale>> GetSalesHistoryAsync(SalesFilter filter, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb => Paginate(ApplySalesFilters(wb.SalesHistory, filter), filter.Page, filter.PageSize), ct);

    public Task<PagedResult<Return>> GetReturnsAsync(ReturnFilter filter, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb => Paginate(ApplyReturnFilters(wb.Returns, filter), filter.Page, filter.PageSize), ct);

    public Task<PagedResult<Amendment>> GetAmendmentsAsync(AmendmentFilter filter, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb => Paginate(ApplyAmendmentFilters(wb.Amendments, filter, wb.Sales), filter.Page, filter.PageSize), ct);

    public Task<Totals> GetSalesTotalsAsync(SalesFilter filter, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb =>
        {
            var filtered = ApplySalesFilters(wb.Sales, filter).ToList();
            return new Totals
            {
                BillCount = filtered.Count,
                NetSalesSum = filtered.Sum(s => s.NetSales)
            };
        }, ct);

    public Task<Totals> GetSalesHistoryTotalsAsync(SalesFilter filter, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb =>
        {
            var filtered = ApplySalesFilters(wb.SalesHistory, filter).ToList();
            return new Totals
            {
                BillCount = filtered.Count,
                NetSalesSum = filtered.Sum(s => s.NetSales)
            };
        }, ct);

    public Task<Totals> GetReturnsTotalsAsync(ReturnFilter filter, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb =>
        {
            var filtered = ApplyReturnFilters(wb.Returns, filter).ToList();
            return new Totals
            {
                BillCount = filtered.Count,
                NetSalesSum = filtered.Sum(r => r.NetSales)
            };
        }, ct);

    public Task<Totals> GetAmendmentsTotalsAsync(AmendmentFilter filter, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb =>
        {
            var filtered = ApplyAmendmentFilters(wb.Amendments, filter, wb.Sales).ToList();
            return new Totals
            {
                BillCount = filtered.Count,
                NetSalesSum = filtered.Sum(a => a.NetSales)
            };
        }, ct);

    public Task<PaymentTotals> GetPaymentTotalsAsync(SalesFilter filter, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb =>
        {
            var baseFilter = new SalesFilter
            {
                SearchText = filter.SearchText,
                DateFrom = filter.DateFrom,
                DateTo = filter.DateTo,
                PartyName = filter.PartyName,
                PartyId = filter.PartyId,
                DeliveryStatus = filter.DeliveryStatus,
                SalespersonId = filter.SalespersonId
            };
            var matchingSales = ApplySalesFilters(wb.Sales, baseFilter).ToList();
            var paid = matchingSales.Where(s => s.PaymentStatus == PaymentStatus.Paid).ToList();
            var notReceived = matchingSales.Where(s => s.PaymentStatus == PaymentStatus.NotRecorded).ToList();

            return new PaymentTotals
            {
                PaidCount = paid.Count,
                PaidAmount = paid.Sum(s => s.NetSales),
                NotReceivedCount = notReceived.Count,
                NotReceivedAmount = notReceived.Sum(s => s.NetSales)
            };
        }, ct);

    public Task<IReadOnlyList<SalespersonSummaryCard>> GetSalespersonSummariesAsync(SalesFilter filter, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb =>
        {
            // Apply any date or search filters (excluding SalespersonId so we get all salespeople)
            var baseFilter = new SalesFilter
            {
                SearchText = filter.SearchText,
                DateFrom = filter.DateFrom,
                DateTo = filter.DateTo,
                PartyName = filter.PartyName,
                PartyId = filter.PartyId,
                DeliveryStatus = filter.DeliveryStatus
            };
            var matchingSales = ApplySalesFilters(wb.Sales, baseFilter).ToList();

            var retFilter = new ReturnFilter
            {
                SearchText = filter.SearchText,
                DateFrom = filter.DateFrom,
                DateTo = filter.DateTo,
                PartyName = filter.PartyName,
                PartyId = filter.PartyId
            };
            var matchingReturns = ApplyReturnFilters(wb.Returns, retFilter).ToList();

            // Group sales by valid SMN SalespersonId
            var salesBySp = matchingSales
                .Where(s => IdGenerator.IsValidSalespersonId(s.SalespersonId))
                .GroupBy(s => IdGenerator.NormalizeSalespersonId(s.SalespersonId), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            // Group returns by valid SMN SalespersonId
            var returnsBySp = matchingReturns
                .Where(r => IdGenerator.IsValidSalespersonId(r.SalespersonId))
                .GroupBy(r => IdGenerator.NormalizeSalespersonId(r.SalespersonId), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            // Collect all distinct valid SMN IDs from the alias service and from the workbook
            var spMap = _aliasService.GetAllSalespeople()
                .Where(sp => IdGenerator.IsValidSalespersonId(sp.Id))
                .ToDictionary(sp => IdGenerator.NormalizeSalespersonId(sp.Id), sp => sp, StringComparer.OrdinalIgnoreCase);

            var allSpIds = new HashSet<string>(spMap.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var key in salesBySp.Keys) allSpIds.Add(key);
            foreach (var key in returnsBySp.Keys) allSpIds.Add(key);

            var cards = new List<SalespersonSummaryCard>();

            foreach (var id in allSpIds.OrderBy(x => x))
            {
                spMap.TryGetValue(id, out var sp);
                var displayName = sp?.DisplayName ?? "";

                salesBySp.TryGetValue(id, out var spSales);
                spSales ??= new List<Sale>();

                returnsBySp.TryGetValue(id, out var spReturns);
                spReturns ??= new List<Return>();

                // Skip entries with 0 sales and 0 returns if they are not in the predefined alias list
                if (spSales.Count == 0 && spReturns.Count == 0 && sp == null)
                    continue;

                // If displayName is empty, try to get salesperson name from the sales rows
                if (string.IsNullOrWhiteSpace(displayName) && spSales.Count > 0)
                {
                    var firstRaw = spSales.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.SalespersonRaw))?.SalespersonRaw ?? "";
                    var parenIdx = firstRaw.IndexOf('-');
                    displayName = parenIdx > 0 ? firstRaw.Substring(0, parenIdx).Trim() : firstRaw.Trim();
                }

                var paid = spSales.Where(s => s.PaymentStatus == PaymentStatus.Paid).ToList();
                var notReceived = spSales.Where(s => s.PaymentStatus == PaymentStatus.NotRecorded).ToList();

                cards.Add(new SalespersonSummaryCard
                {
                    Id = id,
                    DisplayName = displayName,
                    BillCount = spSales.Count,
                    TotalSalesAmount = spSales.Sum(s => s.NetSales),
                    PaidCount = paid.Count,
                    PaidAmount = paid.Sum(s => s.NetSales),
                    NotReceivedCount = notReceived.Count,
                    NotReceivedAmount = notReceived.Sum(s => s.NetSales),
                    ReturnsCount = spReturns.Count,
                    ReturnsAmount = spReturns.Sum(r => r.NetSales)
                });
            }

            return (IReadOnlyList<SalespersonSummaryCard>)cards;
        }, ct);

    public Task<IReadOnlyList<string>> GetDistinctPartiesAsync(CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb => (IReadOnlyList<string>)wb.Sales.Select(s => s.PartyName)
            .Concat(wb.SalesHistory.Select(s => s.PartyName))
            .Concat(wb.Returns.Select(r => r.PartyName))
            .Concat(wb.Amendments.Select(a => a.PartyName))
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p)
            .ToList(), ct);

    public Task<IReadOnlyList<Party>> GetDistinctPartyListAsync(CancellationToken ct = default)
        => RunWorkbookQueryAsync((wb, customParties) => (IReadOnlyList<Party>)wb.Sales.Select(s => new Party { Id = s.PartyId, Name = s.PartyName })
            .Concat(wb.SalesHistory.Select(s => new Party { Id = s.PartyId, Name = s.PartyName }))
            .Concat(wb.Returns.Select(r => new Party { Id = r.PartyId, Name = r.PartyName }))
            .Concat(wb.Amendments.Select(a => new Party { Id = a.PartyId, Name = a.PartyName }))
            .Concat(customParties)
            .Where(p => !string.IsNullOrWhiteSpace(p.Id))
            .GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(p => p.Name)
            .ToList(), ct);

    public Task<IReadOnlyList<Sale>> GetAllSalesForLookupAsync(CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb => (IReadOnlyList<Sale>)wb.Sales.OrderByDescending(s => s.BillDate).Take(300).ToList(), ct);

    public async Task<OperationResult> AddSaleAsync(Sale sale, CancellationToken ct = default)
    {
        if (sale == null)
            return OperationResult.Fail("Sale details cannot be empty.");

        if (string.IsNullOrWhiteSpace(sale.BillRefNo))
            return OperationResult.Fail("Bill Reference No is required.");

        var wb = await GetWorkbookAsync(ct);

        if (string.IsNullOrWhiteSpace(sale.SalespersonId) && !string.IsNullOrWhiteSpace(sale.SalespersonRaw))
            sale.SalespersonId = IdGenerator.ExtractSalespersonId(sale.SalespersonRaw);
        else if (!string.IsNullOrWhiteSpace(sale.SalespersonId))
            sale.SalespersonId = sale.SalespersonId.Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(sale.PartyId) && !string.IsNullOrWhiteSpace(sale.PartyName))
            sale.PartyId = IdGenerator.GeneratePartyId(sale.PartyName);

        if (string.IsNullOrWhiteSpace(sale.Month))
            sale.Month = sale.BillDate.ToString("MMM-yyyy").ToUpperInvariant();

        Workbook snapshotToSave;
        lock (_workbookListLock)
        {
            wb.Sales.Insert(0, sale);
            snapshotToSave = CreateWorkbookSnapshotLocked(wb);
        }
        await _cacheService.SaveAsync(snapshotToSave, ct);

        var synced = await RecordAndSyncDeltaAsync(new CentralDeltaRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Kind = DeltaKind.AddSale,
            CreatedAtUtc = DateTime.UtcNow,
            WorkbookVersion = GetActiveCloudVersion(),
            Sale = sale
        }, ct);

        return OperationResult.Ok(synced
            ? $"Sale {sale.BillRefNo} added and synced to Google Drive Hub."
            : $"Sale {sale.BillRefNo} added locally.");
    }

    public async Task<OperationResult> UpdateSalePaymentStatusAsync(string billRefNo, PaymentStatus status, decimal paymentAmount, DateTime? paymentDate, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(billRefNo))
            return OperationResult.Fail("Bill Reference No is required.");

        var wb = await GetWorkbookAsync(ct);
        var matching = wb.Sales.FirstOrDefault(s => string.Equals(s.BillRefNo?.Trim(), billRefNo.Trim(), StringComparison.OrdinalIgnoreCase));
        if (matching == null)
            return OperationResult.Fail($"Bill {billRefNo} not found in sales register.");

        if (status == PaymentStatus.NotRecorded && matching.HasGrnRecorded)
        {
            var grnLabel = string.IsNullOrWhiteSpace(matching.GrnNumber)
                ? "GRN details are recorded"
                : $"GRN #{matching.GrnNumber} is recorded";
            return OperationResult.Fail($"Bill {matching.BillRefNo} is Paid because {grnLabel}. Clear the GRN in PO / GRN entry if this bill is still pending.");
        }

        if (status == PaymentStatus.Paid)
        {
            matching.PaymentAmount = paymentAmount > 0 ? paymentAmount : matching.NetSales;
            matching.PaymentDate = paymentDate ?? DateTime.Today;
        }
        else
        {
            matching.PaymentAmount = null;
            matching.PaymentDate = null;
        }

        await _cacheService.SaveAsync(CreateWorkbookSnapshotLocked(wb), ct);

        var synced = await RecordAndSyncDeltaAsync(new CentralDeltaRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Kind = DeltaKind.UpdatePayment,
            CreatedAtUtc = DateTime.UtcNow,
            WorkbookVersion = GetActiveCloudVersion(),
            BillRefNo = billRefNo.Trim(),
            PaymentStatus = status,
            PaymentAmount = matching.PaymentAmount,
            PaymentDate = matching.PaymentDate
        }, ct);

        return OperationResult.Ok(synced
            ? $"Payment status for bill {billRefNo} updated to {status} and synced."
            : $"Payment status for bill {billRefNo} updated to {status}.");
    }

    public async Task<OperationResult> UpdateSaleDocumentsAsync(
        string billRefNo,
        DateTime billDate,
        DeliveryStatus deliveryStatus,
        string? poNumber,
        string? grnNumber,
        DateTime? grnDate,
        decimal? grnAmount,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(billRefNo))
            return OperationResult.Fail("Bill Reference No is required.");

        var wb = await GetWorkbookAsync(ct);
        var cleanRef = billRefNo.Trim();
        var matching = wb.Sales.FirstOrDefault(s =>
                           s.BillRefNo.Equals(cleanRef, StringComparison.OrdinalIgnoreCase) &&
                           s.BillDate.Date == billDate.Date)
                       ?? wb.Sales.FirstOrDefault(s =>
                           s.BillRefNo.Equals(cleanRef, StringComparison.OrdinalIgnoreCase));

        if (matching == null)
            return OperationResult.Fail($"Bill {billRefNo} not found in sales register.");

        matching.DeliveryStatus = deliveryStatus;
        matching.PoNumber = poNumber?.Trim() ?? string.Empty;
        matching.GrnNumber = grnNumber?.Trim() ?? string.Empty;
        matching.GrnDate = !string.IsNullOrWhiteSpace(matching.GrnNumber)
            ? (grnDate ?? matching.GrnDate ?? DateTime.Today)
            : grnDate;
        matching.GrnAmount = grnAmount;
        if (!string.IsNullOrWhiteSpace(matching.GrnNumber) || !string.IsNullOrWhiteSpace(matching.PoNumber))
            matching.GrnRequired = GrnRequired.Yes;

        await _cacheService.SaveAsync(CreateWorkbookSnapshotLocked(wb), ct);

        var synced = await RecordAndSyncDeltaAsync(new CentralDeltaRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Kind = DeltaKind.UpdateDocuments,
            CreatedAtUtc = DateTime.UtcNow,
            WorkbookVersion = GetActiveCloudVersion(),
            BillRefNo = cleanRef,
            BillDate = matching.BillDate,
            DeliveryStatus = matching.DeliveryStatus,
            PoNumber = matching.PoNumber,
            GrnNumber = matching.GrnNumber,
            GrnDate = matching.GrnDate,
            GrnAmount = matching.GrnAmount
        }, ct);

        var paymentNote = matching.HasGrnRecorded ? " (Payment Status: Paid)" : string.Empty;
        return OperationResult.Ok(synced
            ? $"PO/GRN details for bill {cleanRef} saved{paymentNote} and synced."
            : $"PO/GRN details for bill {cleanRef} saved locally{paymentNote}.");
    }

    public async Task<OperationResult> AddReturnAsync(Return ret, CancellationToken ct = default)
    {
        if (ret == null)
            return OperationResult.Fail("Return details cannot be empty.");

        if (string.IsNullOrWhiteSpace(ret.BillRefNo))
            return OperationResult.Fail("Bill Reference No is required.");

        var wb = await GetWorkbookAsync(ct);

        if (string.IsNullOrWhiteSpace(ret.SalespersonId) && !string.IsNullOrWhiteSpace(ret.SalespersonRaw))
            ret.SalespersonId = IdGenerator.ExtractSalespersonId(ret.SalespersonRaw);
        else if (!string.IsNullOrWhiteSpace(ret.SalespersonId))
            ret.SalespersonId = ret.SalespersonId.Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(ret.PartyId) && !string.IsNullOrWhiteSpace(ret.PartyName))
            ret.PartyId = IdGenerator.GeneratePartyId(ret.PartyName);

        if (string.IsNullOrWhiteSpace(ret.Month))
            ret.Month = ret.BillDate.ToString("MMM-yyyy").ToUpperInvariant();

        ret.NetSales = -Math.Abs(ret.NetSales);

        Workbook snapshotToSave;
        lock (_workbookListLock)
        {
            wb.Returns.Insert(0, ret);
            snapshotToSave = CreateWorkbookSnapshotLocked(wb);
        }
        await _cacheService.SaveAsync(snapshotToSave, ct);

        var synced = await RecordAndSyncDeltaAsync(new CentralDeltaRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Kind = DeltaKind.AddReturn,
            CreatedAtUtc = DateTime.UtcNow,
            WorkbookVersion = GetActiveCloudVersion(),
            Return = ret
        }, ct);

        return OperationResult.Ok(synced
            ? $"Return for bill {ret.BillRefNo} added and synced to Google Drive Hub."
            : $"Return for bill {ret.BillRefNo} added successfully.");
    }

    public async Task<OperationResult> AddAmendmentAsync(Amendment amendment, CancellationToken ct = default)
    {
        if (amendment == null)
            return OperationResult.Fail("Amendment details cannot be empty.");

        if (string.IsNullOrWhiteSpace(amendment.BillRefNo))
            return OperationResult.Fail("Bill Reference No is required.");

        var wb = await GetWorkbookAsync(ct);

        if (string.IsNullOrWhiteSpace(amendment.PartyId) && !string.IsNullOrWhiteSpace(amendment.PartyName))
            amendment.PartyId = IdGenerator.GeneratePartyId(amendment.PartyName);

        Workbook snapshotToSave;
        lock (_workbookListLock)
        {
            wb.Amendments.Insert(0, amendment);
            snapshotToSave = CreateWorkbookSnapshotLocked(wb);
        }
        await _cacheService.SaveAsync(snapshotToSave, ct);

        var synced = await RecordAndSyncDeltaAsync(new CentralDeltaRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Kind = DeltaKind.AddAmendment,
            CreatedAtUtc = DateTime.UtcNow,
            WorkbookVersion = GetActiveCloudVersion(),
            Amendment = amendment
        }, ct);

        return OperationResult.Ok(synced
            ? $"Amendment for bill {amendment.BillRefNo} added and synced to Google Drive Hub."
            : $"Amendment for bill {amendment.BillRefNo} added successfully.");
    }

    public async Task<OperationResult> AddPartyAsync(Party party, CancellationToken ct = default)
    {
        if (party == null || string.IsNullOrWhiteSpace(party.Name))
            return OperationResult.Fail("Party Name is required.");

        await EnsureCustomMetadataLoadedAsync(ct);
        var partyId = string.IsNullOrWhiteSpace(party.Id) ? IdGenerator.GeneratePartyId(party.Name) : party.Id.Trim().ToUpperInvariant();
        var newParty = new Party { Id = partyId, Name = party.Name.Trim() };

        List<Party>? partiesSnapshot = null;
        lock (_workbookListLock)
        {
            if (!_customParties.Any(p => string.Equals(p.Id, partyId, StringComparison.OrdinalIgnoreCase)))
            {
                _customParties.Add(newParty);
                partiesSnapshot = _customParties.ToList();
            }
        }
        if (partiesSnapshot != null)
            await SaveJsonListAsync(_customPartiesPath, partiesSnapshot, ct);

        var synced = await RecordAndSyncDeltaAsync(new CentralDeltaRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Kind = DeltaKind.AddParty,
            CreatedAtUtc = DateTime.UtcNow,
            WorkbookVersion = GetActiveCloudVersion(),
            Party = newParty
        }, ct);

        return OperationResult.Ok(synced
            ? $"Party '{newParty.Name}' ({newParty.Id}) added and synced."
            : $"Party '{newParty.Name}' ({newParty.Id}) added successfully.");
    }

    public async Task<OperationResult> AddSalespersonAsync(Salesperson salesperson, CancellationToken ct = default)
    {
        if (salesperson == null || string.IsNullOrWhiteSpace(salesperson.Id) || string.IsNullOrWhiteSpace(salesperson.DisplayName))
            return OperationResult.Fail("Salesman ID and Display Name are required.");

        var normalizedId = IdGenerator.NormalizeSalespersonId(salesperson.Id);
        if (string.IsNullOrEmpty(normalizedId))
            return OperationResult.Fail("Salesman ID must start with 'SMN' followed by numbers (e.g. SMN00008).");

        await EnsureCustomMetadataLoadedAsync(ct);
        var normalized = new Salesperson
        {
            Id = normalizedId,
            DisplayName = salesperson.DisplayName.Trim(),
            Aliases = salesperson.Aliases ?? Array.Empty<string>(),
            IsAdminOnly = salesperson.IsAdminOnly
        };

        _aliasService.AddSalesperson(normalized);
        await PersistCustomSalespersonAsync(normalized, ct);

        var synced = await RecordAndSyncDeltaAsync(new CentralDeltaRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Kind = DeltaKind.AddSalesperson,
            CreatedAtUtc = DateTime.UtcNow,
            WorkbookVersion = GetActiveCloudVersion(),
            Salesperson = normalized
        }, ct);

        return OperationResult.Ok(synced
            ? $"Salesman '{normalized.DisplayWithId}' added and synced."
            : $"Salesman '{normalized.DisplayWithId}' registered locally.");
    }

    public Task<IReadOnlyList<string>> GetDistinctSalespeopleAsync(CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb => (IReadOnlyList<string>)wb.Sales.Select(s => s.SalespersonId)
            .Concat(wb.SalesHistory.Select(s => s.SalespersonId))
            .Concat(wb.Returns.Select(r => r.SalespersonId))
            .Select(IdGenerator.NormalizeSalespersonId)
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id)
            .ToList(), ct);

    public Task<IReadOnlyList<MonthOption>> GetAvailableMonthsAsync(string? salespersonId = null, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb =>
        {
            var monthSet = new HashSet<(int Year, int Month)>();
            var targetSp = string.IsNullOrWhiteSpace(salespersonId) ? null : salespersonId.Trim();

            IEnumerable<Sale> sales = wb.Sales;
            IEnumerable<Return> returns = wb.Returns;
            IEnumerable<Amendment> amendments = wb.Amendments;

            if (targetSp != null)
            {
                var matchedSales = sales.Where(s => string.Equals(s.SalespersonId?.Trim(), targetSp, StringComparison.OrdinalIgnoreCase)).ToList();
                sales = matchedSales;
                returns = returns.Where(r => string.Equals(r.SalespersonId?.Trim(), targetSp, StringComparison.OrdinalIgnoreCase));

                var spBills = matchedSales
                    .Select(s => s.BillRefNo)
                    .Where(b => !string.IsNullOrWhiteSpace(b))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                amendments = amendments.Where(a => spBills.Contains(a.BillRefNo));
            }

            foreach (var s in sales)
            {
                if (s.BillDate.Year >= 2000)
                    monthSet.Add((s.BillDate.Year, s.BillDate.Month));
            }

            foreach (var r in returns)
            {
                if (r.BillDate.Year >= 2000)
                    monthSet.Add((r.BillDate.Year, r.BillDate.Month));
            }

            foreach (var a in amendments)
            {
                if (a.BillDate.Year >= 2000)
                    monthSet.Add((a.BillDate.Year, a.BillDate.Month));
            }

            return (IReadOnlyList<MonthOption>)monthSet
                .OrderByDescending(m => m.Year)
                .ThenByDescending(m => m.Month)
                .Select(m => new MonthOption(m.Year, m.Month))
                .ToList();
        }, ct);

    public async Task<RefreshResult> RefreshAsync(CancellationToken ct = default)
    {
        await EnsureCustomMetadataLoadedAsync(ct);

        if (_cloudHub is { IsConfigured: true })
            return await RefreshFromCloudHubAsync(ct);

        try
        {
            using var stream = await _mailService.FetchLatestWorkbookAsync(ct);
            if (stream == null)
            {
                return new RefreshResult
                {
                    Success = false,
                    ErrorMessage = "Failed to fetch workbook. Ensure a sales register file is available."
                };
            }

            return await ParseValidateAndCommitAsync(stream, saveCloudBase: false, ct);
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to refresh sales data", ex);
            return new RefreshResult
            {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    public async Task<RefreshResult> UploadWorkbookAsync(
        Stream excelStream,
        string fileName,
        bool mergeWithExisting = true,
        CancellationToken ct = default)
    {
        if (excelStream == null)
        {
            return new RefreshResult
            {
                Success = false,
                ErrorMessage = "No Excel file was selected."
            };
        }

        if (string.IsNullOrWhiteSpace(fileName) ||
            (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) &&
             !fileName.EndsWith(".xlsm", StringComparison.OrdinalIgnoreCase)))
        {
            return new RefreshResult
            {
                Success = false,
                ErrorMessage = "Please select a valid .xlsx or .xlsm Excel workbook."
            };
        }

        try
        {
            await EnsureCustomMetadataLoadedAsync(ct);

            // Copy into a seekable MemoryStream (Android/Windows file pickers may return unseekable streams).
            using var ms = new MemoryStream();
            await excelStream.CopyToAsync(ms, ct);
            if (ms.Length == 0)
            {
                return new RefreshResult
                {
                    Success = false,
                    ErrorMessage = "The selected Excel file is empty."
                };
            }

            ms.Position = 0;
            var incomingWorkbook = await ParseAndValidateAsync(ms, allowPartialDailySheets: mergeWithExisting, ct);
            if (!incomingWorkbook.IsValid)
            {
                return new RefreshResult
                {
                    Success = false,
                    ErrorMessage = incomingWorkbook.ValidationError
                };
            }

            var policy = await GetRetentionPolicyAsync(ct);

            Workbook finalWorkbook = incomingWorkbook;
            byte[] finalXlsxBytes;
            WorkbookMergeOutput? mergeOutput = null;
            var bakedDeltaIds = new List<string>();
            int duplicatesRemoved = 0;

            if (mergeWithExisting)
            {
                var existingWorkbook = await BuildExistingSnapshotForMergeAsync(bakedDeltaIds, ct);
                if (existingWorkbook != null &&
                    (existingWorkbook.Sales.Count > 0 || existingWorkbook.Returns.Count > 0 || existingWorkbook.Amendments.Count > 0))
                {
                    mergeOutput = WorkbookMergeHelper.MergeWorkbooks(
                        existingWorkbook,
                        incomingWorkbook,
                        deduplicate: policy.RemoveDuplicatesOnMerge);
                    finalWorkbook = mergeOutput.MergedWorkbook;
                    duplicatesRemoved += mergeOutput.DuplicatesRemovedCount;
                    EnsureIds(finalWorkbook);
                }
                else
                {
                    if (policy.RemoveDuplicatesOnMerge)
                        duplicatesRemoved += WorkbookMergeHelper.DeduplicateWorkbook(finalWorkbook);

                    var initialValidation = _validator.Validate(finalWorkbook, PaymentStatus.NotRecorded, allowPartialDailySheets: false);
                    if (!initialValidation.IsValid)
                    {
                        return new RefreshResult
                        {
                            Success = false,
                            ErrorMessage = $"Workbook validation failed: {initialValidation.ErrorMessage}"
                        };
                    }
                }
            }
            else if (policy.RemoveDuplicatesOnMerge)
            {
                duplicatesRemoved += WorkbookMergeHelper.DeduplicateWorkbook(finalWorkbook);
            }

            EnsureIds(finalWorkbook);

            var retentionResult = await ApplyRetentionAndArchiveInternalAsync(
                finalWorkbook,
                policy,
                syncArchiveToCloud: true,
                ct);

            bool needsReserialize = mergeOutput != null ||
                                    duplicatesRemoved > 0 ||
                                    retentionResult.TotalRetentionAffected > 0;
            finalXlsxBytes = needsReserialize
                ? await Task.Run(() => WorkbookMergeHelper.SerializeToXlsxBytes(finalWorkbook), ct)
                : ms.ToArray();

            if (_cloudHub is { IsConfigured: true })
            {
                using var uploadStream = new MemoryStream(finalXlsxBytes, writable: false);
                var upload = await _cloudHub.UploadWorkbookAsync(
                    uploadStream,
                    fileName.Trim(),
                    replaceExisting: !mergeWithExisting,
                    bakedDeltaIds: mergeWithExisting ? bakedDeltaIds : null,
                    ct: ct);

                if (!upload.Success)
                {
                    return new RefreshResult
                    {
                        Success = false,
                        ErrorMessage = $"Workbook validated locally, but upload to Google Drive Hub failed: {upload.ErrorMessage}"
                    };
                }

                Preferences.Default.Set(Constants.CloudWorkbookVersionPrefKey, upload.Version ?? string.Empty);
                Preferences.Default.Set(Constants.CloudWorkbookUpdatedUtcPrefKey, upload.UpdatedUtc?.ToString("O") ?? string.Empty);
            }

            await RetireLocalPendingDeltasAsync(clearAll: !mergeWithExisting, bakedDeltaIds, ct);

            var uploadedPath = Path.Combine(FileSystem.AppDataDirectory, Constants.UploadedWorkbookFileName);
            await File.WriteAllBytesAsync(uploadedPath, finalXlsxBytes, ct);
            Preferences.Default.Set(Constants.UploadedWorkbookNamePrefKey, fileName.Trim());

            return await CommitParsedWorkbookAsync(
                finalWorkbook,
                saveCloudBase: true,
                mergeOutput,
                duplicatesRemoved,
                retentionResult,
                ct);
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to import uploaded Excel workbook", ex);
            return new RefreshResult
            {
                Success = false,
                ErrorMessage = $"Could not read Excel file '{fileName}': {ex.Message}"
            };
        }
    }

    public async Task<RefreshResult> RestoreBundledWorkbookAsync(CancellationToken ct = default)
    {
        const string bundledName = "Sri_Indira_Marketing_Sales_Register_Oct-2026.xlsx";

        try
        {
            if (_cloudHub is { IsConfigured: true })
            {
                await using var bundled = await FileSystem.OpenAppPackageFileAsync(bundledName);
                return await UploadWorkbookAsync(bundled, bundledName, mergeWithExisting: false, ct);
            }

            var uploadedPath = Path.Combine(FileSystem.AppDataDirectory, Constants.UploadedWorkbookFileName);
            if (File.Exists(uploadedPath))
                File.Delete(uploadedPath);

            if (File.Exists(_cloudBaseCachePath))
                File.Delete(_cloudBaseCachePath);

            await SaveJsonListAsync(_pendingDeltasPath, new List<CentralDeltaRecord>(), ct);
            Preferences.Default.Remove(Constants.UploadedWorkbookNamePrefKey);
            Preferences.Default.Remove(Constants.CloudWorkbookVersionPrefKey);
            Preferences.Default.Remove(Constants.CloudWorkbookUpdatedUtcPrefKey);

            return await RefreshAsync(ct);
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to restore bundled workbook", ex);
            return new RefreshResult
            {
                Success = false,
                ErrorMessage = $"Failed to restore bundled register: {ex.Message}"
            };
        }
    }

    private Task<RefreshResult> RefreshFromCloudHubAsync(CancellationToken ct) =>
        RefreshFromCloudHubAsync(collectedBillDeltaIds: null, ct);

    private async Task<RefreshResult> RefreshFromCloudHubAsync(List<string>? collectedBillDeltaIds, CancellationToken ct)
    {
        try
        {
            if (_cloudHub == null)
                return new RefreshResult { Success = false, ErrorMessage = "Central Hub service is unavailable." };

            var currentVersion = GetActiveCloudVersion();

            // 1. Flush offline pending mobile deltas first so nothing is lost.
            await FlushPendingDeltasAsync(currentVersion, ct);

            // 2. Check Drive for latest workbook (skip re-downloading bytes when unchanged and base JSON exists).
            var hasLocalBase = File.Exists(_cloudBaseCachePath);
            using var fetch = await _cloudHub.FetchLatestWorkbookAsync(hasLocalBase ? currentVersion : null, ct);
            if (!fetch.Success)
            {
                return new RefreshResult
                {
                    Success = false,
                    ErrorMessage = fetch.ErrorMessage ?? "Failed to sync workbook from Google Drive Hub."
                };
            }

            Workbook? baseWorkbook = null;
            var activeVersion = fetch.Version ?? currentVersion ?? string.Empty;

            if (fetch.Unchanged && hasLocalBase)
            {
                baseWorkbook = await LoadJsonObjectAsync<Workbook>(_cloudBaseCachePath, ct);
            }

            if (baseWorkbook == null)
            {
                Stream? excelStream = fetch.WorkbookStream;
                MemoryStream? refetchStream = null;
                try
                {
                    if (excelStream == null)
                    {
                        using var forced = await _cloudHub.FetchLatestWorkbookAsync(knownVersion: null, ct);
                        if (!forced.Success || forced.WorkbookStream == null)
                        {
                            return new RefreshResult
                            {
                                Success = false,
                                ErrorMessage = forced.ErrorMessage ?? "Could not download workbook from Google Drive Hub."
                            };
                        }
                        refetchStream = new MemoryStream(forced.WorkbookStream.ToArray());
                        excelStream = refetchStream;
                        activeVersion = forced.Version ?? activeVersion;
                        if (!string.IsNullOrWhiteSpace(forced.FileName))
                            Preferences.Default.Set(Constants.UploadedWorkbookNamePrefKey, forced.FileName.Trim());
                    }

                    using var copy = new MemoryStream();
                    await excelStream.CopyToAsync(copy, ct);
                    copy.Position = 0;

                    baseWorkbook = await ParseAndValidateAsync(copy, allowPartialDailySheets: false, ct);
                    if (!baseWorkbook.IsValid)
                    {
                        return new RefreshResult
                        {
                            Success = false,
                            ErrorMessage = baseWorkbook.ValidationError
                        };
                    }

                    var uploadedPath = Path.Combine(FileSystem.AppDataDirectory, Constants.UploadedWorkbookFileName);
                    await File.WriteAllBytesAsync(uploadedPath, copy.ToArray(), ct);
                    await SaveJsonObjectAsync(_cloudBaseCachePath, baseWorkbook, ct);
                }
                finally
                {
                    refetchStream?.Dispose();
                }
            }

            if (!string.IsNullOrWhiteSpace(fetch.FileName))
                Preferences.Default.Set(Constants.UploadedWorkbookNamePrefKey, fetch.FileName.Trim());
            if (!string.IsNullOrWhiteSpace(activeVersion))
                Preferences.Default.Set(Constants.CloudWorkbookVersionPrefKey, activeVersion);
            if (fetch.UpdatedUtc.HasValue)
                Preferences.Default.Set(Constants.CloudWorkbookUpdatedUtcPrefKey, fetch.UpdatedUtc.Value.ToString("O"));

            // 3. Sync Admin Party PO/GRN Rules, Retention Policy & compressed Bill Images alongside refresh
            await SyncPartyRuleBookWithCloudAsync(pushIfNeeded: false, ct);
            var activePolicy = await SyncRetentionPolicyWithCloudAsync(pushIfNeeded: false, ct) ?? _retentionPolicy ?? DataRetentionPolicy.CreateDefault();
            await SyncBillImagesWithCloudAsync(pushPending: true, ct);

            // 4. Overlay mobile deltas stored on Google Drive plus any remaining offline pending deltas.
            var cloudDeltas = await _cloudHub.GetDeltasAsync(activeVersion, ct);
            var pendingDeltas = await LoadJsonListAsync<CentralDeltaRecord>(_pendingDeltasPath, ct);
            var mergedDeltas = MergeAndSortDeltas(
                cloudDeltas.Success ? cloudDeltas.Deltas : Enumerable.Empty<CentralDeltaRecord>(),
                pendingDeltas);

            foreach (var delta in mergedDeltas)
            {
                await ApplyDeltaAsync(baseWorkbook, delta, ct);
                if (collectedBillDeltaIds != null &&
                    !string.IsNullOrWhiteSpace(delta.Id) &&
                    !string.Equals(delta.Kind, DeltaKind.AddParty, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(delta.Kind, DeltaKind.AddSalesperson, StringComparison.OrdinalIgnoreCase))
                {
                    collectedBillDeltaIds.Add(delta.Id);
                }
            }

            int dupesRemoved = activePolicy.RemoveDuplicatesOnMerge
                ? WorkbookMergeHelper.DeduplicateWorkbook(baseWorkbook)
                : 0;

            return await CommitParsedWorkbookAsync(baseWorkbook, saveCloudBase: false, mergeOutput: null, duplicatesRemoved: dupesRemoved, retentionResult: null, ct);
        }
        catch (Exception ex)
        {
            Logger.Error("Cloud hub refresh failed", ex);
            return new RefreshResult
            {
                Success = false,
                ErrorMessage = $"Central Hub refresh failed: {ex.Message}"
            };
        }
    }

    private async Task<Workbook?> BuildExistingSnapshotForMergeAsync(List<string> bakedDeltaIds, CancellationToken ct)
    {
        if (_cloudHub is { IsConfigured: true })
        {
            var refreshed = await RefreshFromCloudHubAsync(bakedDeltaIds, ct);
            if (refreshed.Success && _cachedWorkbook != null)
                return _cachedWorkbook;
        }

        var local = _cachedWorkbook ?? await _cacheService.LoadAsync(ct);
        bool parsedFreshFromFile = false;
        if (local == null)
        {
            try
            {
                using var stream = await _mailService.FetchLatestWorkbookAsync(ct);
                if (stream != null)
                {
                    var parsed = await ParseAndValidateAsync(stream, allowPartialDailySheets: false, ct);
                    if (parsed.IsValid)
                    {
                        local = parsed;
                        parsedFreshFromFile = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warning($"Could not read baseline workbook for merge: {ex.Message}");
            }
        }

        if (local == null)
            return null;

        EnsureIds(local);

        var pending = await LoadJsonListAsync<CentralDeltaRecord>(_pendingDeltasPath, ct);
        foreach (var delta in pending)
        {
            if (parsedFreshFromFile)
                await ApplyDeltaAsync(local, delta, ct);

            if (!string.IsNullOrWhiteSpace(delta.Id) &&
                !string.Equals(delta.Kind, DeltaKind.AddParty, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(delta.Kind, DeltaKind.AddSalesperson, StringComparison.OrdinalIgnoreCase))
            {
                bakedDeltaIds.Add(delta.Id);
            }
        }

        return local;
    }

    private async Task RetireLocalPendingDeltasAsync(bool clearAll, IReadOnlyList<string> bakedDeltaIds, CancellationToken ct)
    {
        await _syncGate.WaitAsync(ct);
        try
        {
            if (clearAll)
            {
                await SaveJsonListAsync(_pendingDeltasPath, new List<CentralDeltaRecord>(), ct);
                return;
            }

            if (bakedDeltaIds.Count == 0)
                return;

            var bakedSet = bakedDeltaIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var current = await LoadJsonListAsync<CentralDeltaRecord>(_pendingDeltasPath, ct);
            current.RemoveAll(d => !string.IsNullOrWhiteSpace(d.Id) && bakedSet.Contains(d.Id));
            await SaveJsonListAsync(_pendingDeltasPath, current, ct);
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private async Task<RefreshResult> ParseValidateAndCommitAsync(Stream stream, bool saveCloudBase, CancellationToken ct)
    {
        var parsedWorkbook = await ParseAndValidateAsync(stream, allowPartialDailySheets: false, ct);
        if (!parsedWorkbook.IsValid)
        {
            return new RefreshResult
            {
                Success = false,
                ErrorMessage = parsedWorkbook.ValidationError
            };
        }

        var policy = await GetRetentionPolicyAsync(ct);
        int dupes = policy.RemoveDuplicatesOnMerge
            ? WorkbookMergeHelper.DeduplicateWorkbook(parsedWorkbook)
            : 0;

        return await CommitParsedWorkbookAsync(parsedWorkbook, saveCloudBase, mergeOutput: null, dupes, retentionResult: null, ct);
    }

    private async Task<Workbook> ParseAndValidateAsync(Stream stream, bool allowPartialDailySheets, CancellationToken ct)
    {
        var parsedWorkbook = await _parser.ParseAsync(stream, ct);
        if (!parsedWorkbook.IsValid)
        {
            Logger.Warning($"Workbook parse failed: {parsedWorkbook.ValidationError}. Retaining last good copy.");
            return new Workbook
            {
                IsValid = false,
                ValidationError = string.IsNullOrWhiteSpace(parsedWorkbook.ValidationError)
                    ? "Workbook could not be parsed. Ensure it matches the sales register template."
                    : $"Workbook parse error: {parsedWorkbook.ValidationError}"
            };
        }

        WorkbookMergeHelper.NormalizeMissingMonths(parsedWorkbook);

        var validation = _validator.Validate(parsedWorkbook, PaymentStatus.NotRecorded, allowPartialDailySheets);
        if (!validation.IsValid)
        {
            Logger.Warning($"Workbook invalid: {validation.ErrorMessage}. Retaining last good copy.");
            return new Workbook
            {
                IsValid = false,
                ValidationError = $"Workbook validation failed: {validation.ErrorMessage}"
            };
        }

        EnsureIds(parsedWorkbook);
        return parsedWorkbook;
    }

    private async Task<RefreshResult> CommitParsedWorkbookAsync(
        Workbook workbook,
        bool saveCloudBase,
        WorkbookMergeOutput? mergeOutput,
        int duplicatesRemoved,
        RetentionExecutionResult? retentionResult,
        CancellationToken ct)
    {
        EnsureIds(workbook);
        if (saveCloudBase)
            await SaveJsonObjectAsync(_cloudBaseCachePath, workbook, ct);

        await _cacheService.SaveAsync(workbook, ct);
        _cachedWorkbook = workbook;
        BumpDataVersion();

        string? retentionNote = retentionResult is { TotalRetentionAffected: > 0 }
            ? (retentionResult.ActionApplied == DataRetentionAction.Compress
                ? $"Compressed {retentionResult.TotalRetentionAffected:N0} rows older than {retentionResult.RetentionMonths}m"
                : $"Deleted {retentionResult.TotalRetentionAffected:N0} rows older than {retentionResult.RetentionMonths}m")
            : null;

        return new RefreshResult
        {
            Success = true,
            RefreshedAt = DateTime.UtcNow,
            SalesCount = workbook.Sales.Count,
            HistoryCount = workbook.SalesHistory.Count,
            ReturnsCount = workbook.Returns.Count,
            AmendmentsCount = workbook.Amendments.Count,
            WasMerged = mergeOutput != null,
            AddedSalesCount = mergeOutput?.AddedSalesCount ?? 0,
            UpdatedSalesCount = mergeOutput?.UpdatedSalesCount ?? 0,
            PreservedSalesCount = mergeOutput?.PreservedSalesCount ?? 0,
            AddedReturnsCount = mergeOutput?.AddedReturnsCount ?? 0,
            UpdatedReturnsCount = mergeOutput?.UpdatedReturnsCount ?? 0,
            AddedAmendmentsCount = mergeOutput?.AddedAmendmentsCount ?? 0,
            UpdatedAmendmentsCount = mergeOutput?.UpdatedAmendmentsCount ?? 0,
            DuplicatesRemovedCount = duplicatesRemoved,
            RetentionAffectedCount = retentionResult?.TotalRetentionAffected ?? 0,
            RetentionSummaryNote = retentionNote
        };
    }

    private string? GetActiveCloudVersion()
    {
        var raw = Preferences.Default.Get(Constants.CloudWorkbookVersionPrefKey, string.Empty);
        return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
    }

    private async Task EnsureCustomMetadataLoadedAsync(CancellationToken ct)
    {
        if (_customMetadataLoaded)
            return;

        await _syncGate.WaitAsync(ct);
        try
        {
            if (_customMetadataLoaded)
                return;

            var parties = await LoadJsonListAsync<Party>(_customPartiesPath, ct);
            lock (_workbookListLock)
            {
                foreach (var p in parties)
                {
                    if (!string.IsNullOrWhiteSpace(p.Id) &&
                        !_customParties.Any(existing => existing.Id.Equals(p.Id, StringComparison.OrdinalIgnoreCase)))
                    {
                        _customParties.Add(p);
                    }
                }
            }

            var salespeople = await LoadJsonListAsync<Salesperson>(_customSalespeoplePath, ct);
            bool prunedInvalidSalespeople = false;
            foreach (var sp in salespeople)
            {
                var validSpId = IdGenerator.NormalizeSalespersonId(sp.Id);
                if (string.IsNullOrEmpty(validSpId))
                {
                    prunedInvalidSalespeople = true;
                    continue;
                }

                sp.Id = validSpId;
                _aliasService.AddSalesperson(sp);
            }

            if (prunedInvalidSalespeople)
            {
                var cleanList = salespeople
                    .Where(sp => IdGenerator.IsValidSalespersonId(sp.Id))
                    .ToList();
                await SaveJsonListAsync(_customSalespeoplePath, cleanList, ct);
            }

            _partyRuleBook = await LoadJsonObjectAsync<PartyRuleBook>(_partyRulesPath, ct) ?? PartyRuleBook.CreateDefault();
            _retentionPolicy = await LoadJsonObjectAsync<DataRetentionPolicy>(_retentionPolicyPath, ct) ?? DataRetentionPolicy.CreateDefault();
            if (_retentionPolicy.RetentionMonths < DataRetentionPolicy.MinimumRetentionMonths)
                _retentionPolicy.RetentionMonths = DataRetentionPolicy.MinimumRetentionMonths;

            _customMetadataLoaded = true;
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private async Task PersistCustomSalespersonAsync(Salesperson salesperson, CancellationToken ct)
    {
        await _syncGate.WaitAsync(ct);
        try
        {
            var list = await LoadJsonListAsync<Salesperson>(_customSalespeoplePath, ct);
            list.RemoveAll(s => s.Id.Equals(salesperson.Id, StringComparison.OrdinalIgnoreCase));
            list.Add(salesperson);
            await SaveJsonListAsync(_customSalespeoplePath, list, ct);
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private async Task<bool> RecordAndSyncDeltaAsync(CentralDeltaRecord delta, CancellationToken ct)
    {
        BumpDataVersion();
        await _syncGate.WaitAsync(ct);
        try
        {
            var pending = await LoadJsonListAsync<CentralDeltaRecord>(_pendingDeltasPath, ct);
            pending.Add(delta);
            await SaveJsonListAsync(_pendingDeltasPath, pending, ct);
        }
        finally
        {
            _syncGate.Release();
        }

        if (_cloudHub is not { IsConfigured: true })
            return false;

        return await FlushPendingDeltasAsync(GetActiveCloudVersion(), ct);
    }

    private async Task<bool> FlushPendingDeltasAsync(string? workbookVersion, CancellationToken ct)
    {
        if (_cloudHub is not { IsConfigured: true })
            return false;

        List<CentralDeltaRecord> pendingSnapshot;
        await _syncGate.WaitAsync(ct);
        try
        {
            pendingSnapshot = await LoadJsonListAsync<CentralDeltaRecord>(_pendingDeltasPath, ct);
        }
        finally
        {
            _syncGate.Release();
        }

        if (pendingSnapshot.Count == 0)
            return true;

        var pushResult = await _cloudHub.PushDeltasAsync(pendingSnapshot, workbookVersion, ct);
        if (!pushResult.Success)
            return false;

        var sentIds = pendingSnapshot.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        await _syncGate.WaitAsync(ct);
        try
        {
            var current = await LoadJsonListAsync<CentralDeltaRecord>(_pendingDeltasPath, ct);
            current.RemoveAll(d => sentIds.Contains(d.Id));
            await SaveJsonListAsync(_pendingDeltasPath, current, ct);
        }
        finally
        {
            _syncGate.Release();
        }

        return true;
    }

    private static List<CentralDeltaRecord> MergeAndSortDeltas(
        IEnumerable<CentralDeltaRecord> cloudDeltas,
        IEnumerable<CentralDeltaRecord> pendingDeltas)
    {
        var map = new Dictionary<string, CentralDeltaRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in cloudDeltas)
        {
            if (!string.IsNullOrWhiteSpace(d.Id))
                map[d.Id] = d;
        }

        foreach (var d in pendingDeltas)
        {
            if (!string.IsNullOrWhiteSpace(d.Id))
                map[d.Id] = d;
        }

        return map.Values.OrderBy(d => d.CreatedAtUtc).ToList();
    }

    private async Task ApplyDeltaAsync(Workbook wb, CentralDeltaRecord delta, CancellationToken ct)
    {
        switch (delta.Kind)
        {
            case DeltaKind.AddSale when delta.Sale != null:
                lock (_workbookListLock)
                {
                    wb.Sales.RemoveAll(s =>
                        s.BillRefNo.Equals(delta.Sale.BillRefNo, StringComparison.OrdinalIgnoreCase) &&
                        s.BillDate.Date == delta.Sale.BillDate.Date);
                    wb.Sales.Insert(0, delta.Sale);
                }
                break;

            case DeltaKind.UpdatePayment when !string.IsNullOrWhiteSpace(delta.BillRefNo):
                lock (_workbookListLock)
                {
                    var target = wb.Sales.FirstOrDefault(s =>
                        s.BillRefNo.Equals(delta.BillRefNo.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (target != null)
                    {
                        if (delta.PaymentStatus == PaymentStatus.Paid)
                        {
                            target.PaymentAmount = delta.PaymentAmount > 0 ? delta.PaymentAmount : target.NetSales;
                            target.PaymentDate = delta.PaymentDate ?? DateTime.Today;
                        }
                        else
                        {
                            target.PaymentAmount = null;
                            target.PaymentDate = null;
                        }
                    }
                }
                break;

            case DeltaKind.UpdateDocuments when !string.IsNullOrWhiteSpace(delta.BillRefNo):
                lock (_workbookListLock)
                {
                    var docTarget = (delta.BillDate.HasValue
                            ? wb.Sales.FirstOrDefault(s =>
                                s.BillRefNo.Equals(delta.BillRefNo.Trim(), StringComparison.OrdinalIgnoreCase) &&
                                s.BillDate.Date == delta.BillDate.Value.Date)
                            : null)
                        ?? wb.Sales.FirstOrDefault(s =>
                            s.BillRefNo.Equals(delta.BillRefNo.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (docTarget != null)
                    {
                        if (delta.DeliveryStatus.HasValue)
                            docTarget.DeliveryStatus = delta.DeliveryStatus.Value;
                        docTarget.PoNumber = delta.PoNumber?.Trim() ?? string.Empty;
                        docTarget.GrnNumber = delta.GrnNumber?.Trim() ?? string.Empty;
                        docTarget.GrnDate = delta.GrnDate;
                        docTarget.GrnAmount = delta.GrnAmount;
                        if (!string.IsNullOrWhiteSpace(docTarget.GrnNumber) || !string.IsNullOrWhiteSpace(docTarget.PoNumber))
                            docTarget.GrnRequired = GrnRequired.Yes;
                    }
                }
                break;

            case DeltaKind.AddReturn when delta.Return != null:
                lock (_workbookListLock)
                {
                    wb.Returns.RemoveAll(r =>
                        r.BillRefNo.Equals(delta.Return.BillRefNo, StringComparison.OrdinalIgnoreCase) &&
                        r.BillDate.Date == delta.Return.BillDate.Date);
                    wb.Returns.Insert(0, delta.Return);
                }
                break;

            case DeltaKind.AddAmendment when delta.Amendment != null:
                lock (_workbookListLock)
                {
                    wb.Amendments.RemoveAll(a =>
                        a.BillRefNo.Equals(delta.Amendment.BillRefNo, StringComparison.OrdinalIgnoreCase) &&
                        a.BillDate.Date == delta.Amendment.BillDate.Date);
                    wb.Amendments.Insert(0, delta.Amendment);
                }
                break;

            case DeltaKind.AddParty when delta.Party != null && !string.IsNullOrWhiteSpace(delta.Party.Id):
            {
                List<Party>? partiesSnapshot = null;
                lock (_workbookListLock)
                {
                    if (!_customParties.Any(p => p.Id.Equals(delta.Party.Id, StringComparison.OrdinalIgnoreCase)))
                    {
                        _customParties.Add(delta.Party);
                        partiesSnapshot = _customParties.ToList();
                    }
                }
                if (partiesSnapshot != null)
                    await SaveJsonListAsync(_customPartiesPath, partiesSnapshot, ct);
                break;
            }

            case DeltaKind.AddSalesperson when delta.Salesperson != null && IdGenerator.IsValidSalespersonId(delta.Salesperson.Id):
                delta.Salesperson.Id = IdGenerator.NormalizeSalespersonId(delta.Salesperson.Id);
                _aliasService.AddSalesperson(delta.Salesperson);
                await PersistCustomSalespersonAsync(delta.Salesperson, ct);
                break;
        }
    }

    private static async Task<List<T>> LoadJsonListAsync<T>(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
            return new List<T>();

        try
        {
            var json = await File.ReadAllTextAsync(path, ct);
            return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? new List<T>();
        }
        catch (Exception ex)
        {
            Logger.Warning($"Failed reading list file {path}: {ex.Message}");
            return new List<T>();
        }
    }

    private static async Task SaveJsonListAsync<T>(string path, List<T> items, CancellationToken ct)
    {
        try
        {
            var json = JsonSerializer.Serialize(items, JsonOptions);
            await File.WriteAllTextAsync(path, json, ct);
        }
        catch (Exception ex)
        {
            Logger.Warning($"Failed writing list file {path}: {ex.Message}");
        }
    }

    private static async Task<T?> LoadJsonObjectAsync<T>(string path, CancellationToken ct) where T : class
    {
        if (!File.Exists(path))
            return null;

        try
        {
            var json = await File.ReadAllTextAsync(path, ct);
            return await Task.Run(() => JsonSerializer.Deserialize<T>(json, JsonOptions), ct);
        }
        catch (Exception ex)
        {
            Logger.Warning($"Failed reading object file {path}: {ex.Message}");
            return null;
        }
    }

    private static async Task SaveJsonObjectAsync<T>(string path, T obj, CancellationToken ct)
    {
        try
        {
            var json = await Task.Run(() => JsonSerializer.Serialize(obj, JsonOptions), ct);
            await File.WriteAllTextAsync(path, json, ct);
        }
        catch (Exception ex)
        {
            Logger.Warning($"Failed writing object file {path}: {ex.Message}");
        }
    }

    private IEnumerable<T> ApplySalesFilters<T>(IEnumerable<T> items, SalesFilter filter) where T : Sale
    {
        var query = items;

        if (!string.IsNullOrWhiteSpace(filter.SalespersonId))
        {
            var targetSpId = filter.SalespersonId.Trim();
            query = query.Where(s => string.Equals(s.SalespersonId?.Trim(), targetSpId, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            var terms = SplitSearchTerms(filter.SearchText);
            query = query.Where(s => MatchesAllTerms(
                terms,
                s.BillRefNo,
                s.PartyId,
                s.PartyName,
                s.SalespersonRaw,
                s.SalespersonId,
                s.GrnNumber,
                s.PoNumber,
                s.Remarks));
        }

        if (filter.DateFrom.HasValue)
        {
            query = query.Where(s => s.BillDate.Date >= filter.DateFrom.Value.Date);
        }

        if (filter.DateTo.HasValue)
        {
            query = query.Where(s => s.BillDate.Date <= filter.DateTo.Value.Date);
        }

        if (!string.IsNullOrWhiteSpace(filter.PartyName))
        {
            query = query.Where(s => string.Equals(s.PartyName, filter.PartyName, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filter.PartyId))
        {
            query = query.Where(s => string.Equals(s.PartyId, filter.PartyId, StringComparison.OrdinalIgnoreCase));
        }

        if (filter.DeliveryStatus.HasValue)
        {
            query = query.Where(s => s.DeliveryStatus == filter.DeliveryStatus.Value);
        }

        if (filter.PaymentStatus.HasValue)
        {
            query = query.Where(s => s.PaymentStatus == filter.PaymentStatus.Value);
        }

        // Sorting
        if (!string.IsNullOrWhiteSpace(filter.SortColumn))
        {
            query = filter.SortColumn.ToLowerInvariant() switch
            {
                "billdate" => filter.SortAscending ? query.OrderBy(s => s.BillDate) : query.OrderByDescending(s => s.BillDate),
                "netsales" => filter.SortAscending ? query.OrderBy(s => s.NetSales) : query.OrderByDescending(s => s.NetSales),
                "partyname" => filter.SortAscending ? query.OrderBy(s => s.PartyName) : query.OrderByDescending(s => s.PartyName),
                "billrefno" => filter.SortAscending ? query.OrderBy(s => s.BillRefNo) : query.OrderByDescending(s => s.BillRefNo),
                _ => query.OrderByDescending(s => s.BillDate)
            };
        }
        else
        {
            query = query.OrderByDescending(s => s.BillDate);
        }

        return query;
    }

    private IEnumerable<Return> ApplyReturnFilters(IEnumerable<Return> items, ReturnFilter filter)
    {
        var query = items;

        if (!string.IsNullOrWhiteSpace(filter.SalespersonId))
        {
            var targetSpId = filter.SalespersonId.Trim();
            query = query.Where(r => string.Equals(r.SalespersonId?.Trim(), targetSpId, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            var terms = SplitSearchTerms(filter.SearchText);
            query = query.Where(r => MatchesAllTerms(
                terms,
                r.BillRefNo,
                r.PartyId,
                r.PartyName,
                r.SalespersonRaw,
                r.SalespersonId,
                r.Reason));
        }

        if (filter.DateFrom.HasValue)
        {
            query = query.Where(r => r.BillDate.Date >= filter.DateFrom.Value.Date);
        }

        if (filter.DateTo.HasValue)
        {
            query = query.Where(r => r.BillDate.Date <= filter.DateTo.Value.Date);
        }

        if (!string.IsNullOrWhiteSpace(filter.PartyName))
        {
            query = query.Where(r => string.Equals(r.PartyName, filter.PartyName, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filter.PartyId))
        {
            query = query.Where(r => string.Equals(r.PartyId, filter.PartyId, StringComparison.OrdinalIgnoreCase));
        }

        // Sorting
        if (!string.IsNullOrWhiteSpace(filter.SortColumn))
        {
            query = filter.SortColumn.ToLowerInvariant() switch
            {
                "billdate" => filter.SortAscending ? query.OrderBy(r => r.BillDate) : query.OrderByDescending(r => r.BillDate),
                "netsales" => filter.SortAscending ? query.OrderBy(r => r.NetSales) : query.OrderByDescending(r => r.NetSales),
                "partyname" => filter.SortAscending ? query.OrderBy(r => r.PartyName) : query.OrderByDescending(r => r.PartyName),
                "billrefno" => filter.SortAscending ? query.OrderBy(r => r.BillRefNo) : query.OrderByDescending(r => r.BillRefNo),
                _ => query.OrderByDescending(r => r.BillDate)
            };
        }
        else
        {
            query = query.OrderByDescending(r => r.BillDate);
        }

        return query;
    }

    private IEnumerable<Amendment> ApplyAmendmentFilters(IEnumerable<Amendment> items, AmendmentFilter filter, IEnumerable<Sale>? sales = null)
    {
        var query = items;

        if (!string.IsNullOrWhiteSpace(filter.SalespersonId) && sales != null)
        {
            var targetSpId = filter.SalespersonId.Trim();
            var salespersonBills = sales
                .Where(s => string.Equals(s.SalespersonId?.Trim(), targetSpId, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.BillRefNo)
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            query = query.Where(a => salespersonBills.Contains(a.BillRefNo));
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            var terms = SplitSearchTerms(filter.SearchText);
            query = query.Where(a => MatchesAllTerms(
                terms,
                a.BillRefNo,
                a.PartyId,
                a.PartyName,
                a.AmendmentText));
        }

        if (filter.DateFrom.HasValue)
        {
            query = query.Where(a => a.BillDate.Date >= filter.DateFrom.Value.Date);
        }

        if (filter.DateTo.HasValue)
        {
            query = query.Where(a => a.BillDate.Date <= filter.DateTo.Value.Date);
        }

        if (!string.IsNullOrWhiteSpace(filter.PartyName))
        {
            query = query.Where(a => string.Equals(a.PartyName, filter.PartyName, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filter.PartyId))
        {
            query = query.Where(a => string.Equals(a.PartyId, filter.PartyId, StringComparison.OrdinalIgnoreCase));
        }

        // Sorting
        if (!string.IsNullOrWhiteSpace(filter.SortColumn))
        {
            query = filter.SortColumn.ToLowerInvariant() switch
            {
                "billdate" => filter.SortAscending ? query.OrderBy(a => a.BillDate) : query.OrderByDescending(a => a.BillDate),
                "netsales" => filter.SortAscending ? query.OrderBy(a => a.NetSales) : query.OrderByDescending(a => a.NetSales),
                "partyname" => filter.SortAscending ? query.OrderBy(a => a.PartyName) : query.OrderByDescending(a => a.PartyName),
                "billrefno" => filter.SortAscending ? query.OrderBy(a => a.BillRefNo) : query.OrderByDescending(a => a.BillRefNo),
                _ => query.OrderByDescending(a => a.BillDate)
            };
        }
        else
        {
            query = query.OrderByDescending(a => a.BillDate);
        }

        return query;
    }

    private static string[] SplitSearchTerms(string rawSearch) =>
        rawSearch.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool MatchesAllTerms(string[] terms, params string?[] fields)
    {
        if (terms.Length == 0)
            return true;

        foreach (var term in terms)
        {
            bool matched = false;
            foreach (var field in fields)
            {
                if (!string.IsNullOrWhiteSpace(field) && field.Contains(term, StringComparison.OrdinalIgnoreCase))
                {
                    matched = true;
                    break;
                }
            }
            if (!matched)
                return false;
        }

        return true;
    }

    private static PagedResult<T> Paginate<T>(IEnumerable<T> items, int page, int pageSize)
    {
        var list = items.ToList();
        var totalCount = list.Count;
        var pagedItems = list.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return new PagedResult<T>
        {
            Items = pagedItems,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }

    // =========================================================================
    // First-Priority Party PO / GRN Rules & Collection Tracking
    // =========================================================================

    public async Task<PartyRuleBook> GetPartyRuleBookAsync(CancellationToken ct = default)
    {
        await EnsureCustomMetadataLoadedAsync(ct);

        if (_cloudHub is { IsConfigured: true })
        {
            var synced = await TryQuickPullPartyRulesAsync(ct);
            if (synced != null)
                return synced;
        }

        return _partyRuleBook ??= PartyRuleBook.CreateDefault();
    }

    public async Task<OperationResult> UpdatePartyGroupRuleAsync(
        string groupKey,
        string displayName,
        DocumentRequirementMode mode,
        string? actingUsername = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(groupKey))
            return OperationResult.Fail("Party group key is required.");

        var normalizedKey = groupKey.Trim().ToUpperInvariant();
        var cleanName = string.IsNullOrWhiteSpace(displayName) ? normalizedKey : displayName.Trim();

        return await MutatePartyRuleBookAsync(book =>
        {
            book.GroupRules.RemoveAll(r => r.GroupKey.Equals(normalizedKey, StringComparison.OrdinalIgnoreCase));
            book.GroupRules.Add(new PartyGroupRule
            {
                GroupKey = normalizedKey,
                DisplayName = cleanName,
                Mode = mode,
                UpdatedAtUtc = DateTime.UtcNow
            });
            // Clear stale branch overrides inside the same chain when Admin explicitly sets All Locations.
            book.LocationRules.RemoveAll(l => l.GroupKey.Equals(normalizedKey, StringComparison.OrdinalIgnoreCase));
        }, actingUsername, $"Updated all '{cleanName}' locations to '{mode.ToDisplayLabel()}'.", ct);
    }

    public async Task<OperationResult> UpdatePartyLocationRuleAsync(
        string locationKey,
        string groupKey,
        string displayName,
        string? partyId,
        DocumentRequirementMode mode,
        string? actingUsername = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(locationKey))
            return OperationResult.Fail("Location key is required.");

        var normLoc = locationKey.Trim().ToUpperInvariant();
        var normGroup = string.IsNullOrWhiteSpace(groupKey) ? normLoc : groupKey.Trim().ToUpperInvariant();
        var cleanName = string.IsNullOrWhiteSpace(displayName) ? normLoc : displayName.Trim();

        return await MutatePartyRuleBookAsync(book =>
        {
            book.LocationRules.RemoveAll(r =>
                r.LocationKey.Equals(normLoc, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(partyId) && !string.IsNullOrWhiteSpace(r.PartyId) &&
                 r.PartyId.Equals(partyId.Trim(), StringComparison.OrdinalIgnoreCase)));
            book.LocationRules.Add(new PartyLocationRule
            {
                LocationKey = normLoc,
                GroupKey = normGroup,
                DisplayName = cleanName,
                PartyId = string.IsNullOrWhiteSpace(partyId) ? null : partyId.Trim().ToUpperInvariant(),
                Mode = mode,
                UpdatedAtUtc = DateTime.UtcNow
            });
        }, actingUsername, $"Updated location '{cleanName}' to '{mode.ToDisplayLabel()}'.", ct);
    }

    public async Task<OperationResult> UpdateSaleRuleAsync(
        string billRefNo,
        DateTime billDate,
        string partyName,
        DocumentRequirementMode mode,
        string? actingUsername = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(billRefNo))
            return OperationResult.Fail("Bill Reference No is required.");

        var saleKey = PartyRuleBook.BuildSaleKey(billRefNo, billDate);
        return await MutatePartyRuleBookAsync(book =>
        {
            book.SaleRules.RemoveAll(r => r.SaleKey.Equals(saleKey, StringComparison.OrdinalIgnoreCase));
            book.SaleRules.Add(new SaleDocumentRule
            {
                SaleKey = saleKey,
                BillRefNo = billRefNo.Trim(),
                PartyName = partyName?.Trim() ?? string.Empty,
                Mode = mode,
                UpdatedAtUtc = DateTime.UtcNow
            });
        }, actingUsername, $"Updated Bill #{billRefNo.Trim()} to '{mode.ToDisplayLabel()}'.", ct);
    }

    public async Task<OperationResult> UpdateDefaultOtherPartiesModeAsync(
        DocumentRequirementMode? mode,
        string? actingUsername = null,
        CancellationToken ct = default)
    {
        var label = mode.HasValue ? mode.Value.ToDisplayLabel() : "Excel GRN Column";
        return await MutatePartyRuleBookAsync(book =>
        {
            book.DefaultOtherPartiesMode = mode;
        }, actingUsername, $"Updated default rule for other parties to '{label}'.", ct);
    }

    public async Task<OperationResult> RemoveLocationRuleAsync(
        string locationKey,
        string? actingUsername = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(locationKey))
            return OperationResult.Fail("Location key is required.");

        return await MutatePartyRuleBookAsync(book =>
        {
            book.LocationRules.RemoveAll(r => r.LocationKey.Equals(locationKey.Trim(), StringComparison.OrdinalIgnoreCase));
        }, actingUsername, "Location override removed.", ct);
    }

    public async Task<OperationResult> RemoveSaleRuleAsync(
        string saleKey,
        string? actingUsername = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(saleKey))
            return OperationResult.Fail("Sale key is required.");

        return await MutatePartyRuleBookAsync(book =>
        {
            book.SaleRules.RemoveAll(r => r.SaleKey.Equals(saleKey.Trim(), StringComparison.OrdinalIgnoreCase));
        }, actingUsername, "Sale override removed.", ct);
    }

    public async Task<IReadOnlyList<PartyGroupSummary>> GetDiscoveredPartyGroupsAsync(CancellationToken ct = default)
    {
        var rules = await GetPartyRuleBookAsync(ct).ConfigureAwait(false);
        return await RunWorkbookQueryAsync((wb, customParties) =>
        {
            var grouped = new Dictionary<string, (string DisplayName, int Count, HashSet<string> Branches)>(StringComparer.OrdinalIgnoreCase);

            void AddPartyName(string? name, bool countBill)
            {
                if (string.IsNullOrWhiteSpace(name))
                    return;

                var parts = PartyNameParser.Parse(name);
                if (string.IsNullOrWhiteSpace(parts.GroupKey))
                    return;

                if (!grouped.TryGetValue(parts.GroupKey, out var entry))
                {
                    entry = (parts.GroupDisplayName, 0, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                }

                if (countBill)
                    entry.Count++;

                if (!string.IsNullOrWhiteSpace(parts.LocationDisplay))
                    entry.Branches.Add(parts.LocationDisplay);

                grouped[parts.GroupKey] = entry;
            }

            foreach (var sale in wb.Sales)
                AddPartyName(sale.PartyName, countBill: true);

            foreach (var party in customParties)
                AddPartyName(party.Name, countBill: false);

            foreach (var groupRule in rules.GroupRules)
            {
                if (!string.IsNullOrWhiteSpace(groupRule.GroupKey) && !grouped.ContainsKey(groupRule.GroupKey))
                    grouped[groupRule.GroupKey] = (groupRule.DisplayName, 0, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            }

            var result = new List<PartyGroupSummary>(grouped.Count);
            foreach (var kv in grouped)
            {
                var explicitRule = rules.GroupRules.FirstOrDefault(r => r.GroupKey.Equals(kv.Key, StringComparison.OrdinalIgnoreCase));
                var activeMode = explicitRule?.Mode ?? rules.DefaultOtherPartiesMode ?? DocumentRequirementMode.NotRequired;

                result.Add(new PartyGroupSummary(
                    kv.Key,
                    explicitRule?.DisplayName ?? kv.Value.DisplayName,
                    activeMode,
                    explicitRule != null,
                    kv.Value.Count,
                    kv.Value.Branches.Count,
                    kv.Value.Branches.OrderBy(b => b).Take(5).ToList()));
            }

            return (IReadOnlyList<PartyGroupSummary>)result
                .OrderBy(g => g.ActiveMode.GetSortRank())
                .ThenByDescending(g => g.IsExplicitRule)
                .ThenByDescending(g => g.TotalBillsCount)
                .ThenBy(g => g.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, ct).ConfigureAwait(false);
    }

    public Task<LedgerDateBounds> GetLedgerDateBoundsAsync(string? salespersonId = null, CancellationToken ct = default)
        => RunWorkbookQueryAsync(wb =>
        {
            var targetSp = string.IsNullOrWhiteSpace(salespersonId) ? null : salespersonId.Trim();

            DateTime? minDate = null;
            DateTime? maxDate = null;

            void Track(DateTime dt)
            {
                if (dt.Year < 2000)
                    return;
                var d = dt.Date;
                if (!minDate.HasValue || d < minDate.Value) minDate = d;
                if (!maxDate.HasValue || d > maxDate.Value) maxDate = d;
            }

            IEnumerable<Sale> sales = wb.Sales;
            IEnumerable<Return> returns = wb.Returns;
            IEnumerable<Amendment> amendments = wb.Amendments;

            if (targetSp != null)
            {
                var spSales = sales.Where(s => string.Equals(s.SalespersonId?.Trim(), targetSp, StringComparison.OrdinalIgnoreCase)).ToList();
                sales = spSales;
                returns = returns.Where(r => string.Equals(r.SalespersonId?.Trim(), targetSp, StringComparison.OrdinalIgnoreCase));
                var spBills = spSales.Select(s => s.BillRefNo).Where(b => !string.IsNullOrWhiteSpace(b)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                amendments = amendments.Where(a => spBills.Contains(a.BillRefNo));
            }

            foreach (var s in sales) Track(s.BillDate);
            foreach (var r in returns) Track(r.BillDate);
            foreach (var a in amendments) Track(a.BillDate);

            return new LedgerDateBounds(minDate, maxDate);
        }, ct);

    public async Task<LedgerExportSnapshot> GetLedgerExportSnapshotAsync(SalesFilter filter, CancellationToken ct = default)
    {
        var rules = await GetPartyRuleBookAsync(ct).ConfigureAwait(false);
        return await RunWorkbookQueryAsync(wb =>
        {
            var allSalesItems = BuildDocumentTrackingItems(wb, rules, filter, includeNotRequired: true)
                .OrderByDescending(i => i.SaleItem.BillDate)
                .ThenBy(i => i.SaleItem.BillRefNo, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var returnFilter = new ReturnFilter
            {
                SearchText = filter.SearchText,
                DateFrom = filter.DateFrom,
                DateTo = filter.DateTo,
                PartyName = filter.PartyName,
                PartyId = filter.PartyId,
                SalespersonId = filter.SalespersonId,
                SortColumn = filter.SortColumn,
                SortAscending = filter.SortAscending
            };
            var returns = ApplyReturnFilters(wb.Returns, returnFilter).ToList();

            var amendmentFilter = new AmendmentFilter
            {
                SearchText = filter.SearchText,
                DateFrom = filter.DateFrom,
                DateTo = filter.DateTo,
                PartyName = filter.PartyName,
                PartyId = filter.PartyId,
                SalespersonId = filter.SalespersonId,
                SortColumn = filter.SortColumn,
                SortAscending = filter.SortAscending
            };
            var amendments = ApplyAmendmentFilters(wb.Amendments, amendmentFilter, wb.Sales).ToList();

            var salesTotals = new Totals
            {
                BillCount = allSalesItems.Count,
                NetSalesSum = allSalesItems.Sum(i => i.SaleItem.NetSales)
            };
            var returnsTotals = new Totals
            {
                BillCount = returns.Count,
                NetSalesSum = returns.Sum(r => r.NetSales)
            };
            var amendmentsTotals = new Totals
            {
                BillCount = amendments.Count,
                NetSalesSum = amendments.Sum(a => a.NetSales)
            };

            int paidCount = 0;
            decimal paidAmount = 0m;
            int notReceivedCount = 0;
            decimal notReceivedAmount = 0m;
            foreach (var item in allSalesItems)
            {
                if (item.SaleItem.PaymentStatus == PaymentStatus.Paid)
                {
                    paidCount++;
                    paidAmount += item.SaleItem.NetSales;
                }
                else
                {
                    notReceivedCount++;
                    notReceivedAmount += item.SaleItem.NetSales;
                }
            }

            var paymentTotals = new PaymentTotals
            {
                PaidCount = paidCount,
                PaidAmount = paidAmount,
                NotReceivedCount = notReceivedCount,
                NotReceivedAmount = notReceivedAmount
            };

            var docOverview = ComputeDocumentOverview(
                allSalesItems.Where(i => i.RequirementMode != DocumentRequirementMode.NotRequired).ToList());

            return new LedgerExportSnapshot
            {
                SalesItems = allSalesItems,
                Returns = returns,
                Amendments = amendments,
                SalesTotals = salesTotals,
                ReturnsTotals = returnsTotals,
                AmendmentsTotals = amendmentsTotals,
                PaymentTotals = paymentTotals,
                DocumentOverview = docOverview
            };
        }, ct).ConfigureAwait(false);
    }

    public async Task<DocumentOverviewSummary> GetDocumentOverviewAsync(SalesFilter filter, CancellationToken ct = default)
    {
        var rules = await GetPartyRuleBookAsync(ct).ConfigureAwait(false);
        return await RunWorkbookQueryAsync(wb =>
        {
            var items = BuildDocumentTrackingItems(wb, rules, filter);
            return ComputeDocumentOverview(items);
        }, ct).ConfigureAwait(false);
    }

    private static DocumentOverviewSummary ComputeDocumentOverview(IReadOnlyList<SaleDocumentTrackingItem> items)
    {

        int grnCount = 0;
        decimal grnAmount = 0m;
        int poCount = 0;
        decimal poAmount = 0m;
        int bothCollectedCount = 0;
        decimal bothCollectedAmount = 0m;
        int pendingDeliveredCount = 0;
        decimal pendingDeliveredAmount = 0m;
        int awaitingDeliveryCount = 0;
        decimal awaitingDeliveryAmount = 0m;
        int oldPendingCount = 0;
        decimal oldPendingAmount = 0m;

        var pendingByParty = new Dictionary<string, (string DisplayName, int Count, decimal Amount, DocumentRequirementMode Mode)>(StringComparer.OrdinalIgnoreCase);
        var oldPendingByParty = new Dictionary<string, (string DisplayName, int Count, decimal Amount, DocumentRequirementMode Mode)>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            if (item.HasGrn)
            {
                grnCount++;
                grnAmount += item.SaleItem.NetSales;
            }
            if (item.HasPo)
            {
                poCount++;
                poAmount += item.SaleItem.NetSales;
            }

            if (item.IsCollected)
            {
                bothCollectedCount++;
                bothCollectedAmount += item.SaleItem.NetSales;
            }
            else if (item.IsOlderThanOneMonth)
            {
                oldPendingCount++;
                oldPendingAmount += item.SaleItem.NetSales;
                AccumulatePendingParty(oldPendingByParty, item);
            }
            else
            {
                if (item.IsDelivered)
                {
                    pendingDeliveredCount++;
                    pendingDeliveredAmount += item.SaleItem.NetSales;
                }
                else
                {
                    awaitingDeliveryCount++;
                    awaitingDeliveryAmount += item.SaleItem.NetSales;
                }

                AccumulatePendingParty(pendingByParty, item);
            }
        }

        return new DocumentOverviewSummary
        {
            RequiredBillsCount = items.Count,
            RequiredBillsAmount = items.Sum(i => i.SaleItem.NetSales),
            BothCollectedCount = bothCollectedCount,
            BothCollectedAmount = bothCollectedAmount,
            GrnReceivedCount = grnCount,
            GrnReceivedAmount = grnAmount,
            PoReceivedCount = poCount,
            PoReceivedAmount = poAmount,
            PendingDeliveredCount = pendingDeliveredCount,
            PendingDeliveredAmount = pendingDeliveredAmount,
            AwaitingDeliveryCount = awaitingDeliveryCount,
            AwaitingDeliveryAmount = awaitingDeliveryAmount,
            OldPendingCount = oldPendingCount,
            OldPendingAmount = oldPendingAmount,
            PendingParties = BuildSortedPendingPartySummaries(pendingByParty),
            OldPendingParties = BuildSortedPendingPartySummaries(oldPendingByParty)
        };
    }

    private static void AccumulatePendingParty(
        Dictionary<string, (string DisplayName, int Count, decimal Amount, DocumentRequirementMode Mode)> target,
        SaleDocumentTrackingItem item)
    {
        if (!target.TryGetValue(item.PartyGroupKey, out var entry))
            entry = (item.PartyGroupDisplayName, 0, 0m, item.RequirementMode);

        entry.Count++;
        entry.Amount += item.SaleItem.NetSales;
        if (item.RequirementMode == DocumentRequirementMode.PoAndGrnRequired)
            entry.Mode = DocumentRequirementMode.PoAndGrnRequired;

        target[item.PartyGroupKey] = entry;
    }

    private static List<PartyPendingSummary> BuildSortedPendingPartySummaries(
        Dictionary<string, (string DisplayName, int Count, decimal Amount, DocumentRequirementMode Mode)> map) =>
        map.Select(kv => new PartyPendingSummary(kv.Key, kv.Value.DisplayName, kv.Value.Count, kv.Value.Amount, kv.Value.Mode))
            .OrderByDescending(p => p.PendingCount)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public async Task<PagedResult<SaleDocumentTrackingItem>> GetDocumentTrackingItemsAsync(
        SalesFilter filter,
        string? partyGroupKey = null,
        DocumentCollectionFilter? collectionFilter = null,
        bool? olderThanOneMonth = null,
        CancellationToken ct = default)
    {
        var rules = await GetPartyRuleBookAsync(ct).ConfigureAwait(false);
        return await RunWorkbookQueryAsync(wb =>
        {
            IEnumerable<SaleDocumentTrackingItem> query = BuildDocumentTrackingItems(wb, rules, filter);

            if (!string.IsNullOrWhiteSpace(partyGroupKey))
            {
                var key = partyGroupKey.Trim();
                query = query.Where(i => i.PartyGroupKey.Equals(key, StringComparison.OrdinalIgnoreCase));
            }

            if (olderThanOneMonth.HasValue)
            {
                var wantOld = olderThanOneMonth.Value;
                query = query.Where(i => i.IsOlderThanOneMonth == wantOld);
            }

            query = collectionFilter switch
            {
                // Keep Pending (Delivered) and Awaiting Delivery focused on recent sales (<= 1 month);
                // older (> 1 month) uncollected bills live in the dedicated Old GRN / PO Pending section.
                DocumentCollectionFilter.PendingDelivered => query.Where(i => !i.IsCollected && i.IsDelivered && !i.IsOlderThanOneMonth),
                DocumentCollectionFilter.AwaitingDelivery => query.Where(i => !i.IsCollected && !i.IsDelivered && !i.IsOlderThanOneMonth),
                DocumentCollectionFilter.Received => query.Where(i => i.IsCollected),
                DocumentCollectionFilter.AllUncollected => query.Where(i => !i.IsCollected),
                _ => query
            };

            var ordered = olderThanOneMonth == true
                ? query.OrderBy(i => i.IsCollected ? 2 : (i.IsDelivered ? 0 : 1))
                       .ThenBy(i => i.SaleItem.BillDate)
                : query.OrderBy(i => i.IsCollected ? 2 : (i.IsDelivered ? 0 : 1))
                       .ThenByDescending(i => i.SaleItem.BillDate);

            return Paginate(ordered, filter.Page, filter.PageSize);
        }, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SaleDocumentTrackingItem>> GetDocumentItemsForPartyAsync(
        string? partyId,
        string? partyName,
        string? salespersonId = null,
        CancellationToken ct = default)
    {
        var rules = await GetPartyRuleBookAsync(ct).ConfigureAwait(false);
        return await RunWorkbookQueryAsync(wb =>
        {
            var targetGroupKey = !string.IsNullOrWhiteSpace(partyName)
                ? PartyNameParser.Parse(partyName).GroupKey
                : string.Empty;

            var items = BuildDocumentTrackingItems(wb, rules, new SalesFilter
            {
                SalespersonId = salespersonId
            }, includeNotRequired: true);

            return (IReadOnlyList<SaleDocumentTrackingItem>)items
                .Where(i =>
                    (!string.IsNullOrWhiteSpace(partyId) &&
                     i.SaleItem.PartyId.Equals(partyId.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(partyName) &&
                     i.SaleItem.PartyName.Equals(partyName.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(targetGroupKey) &&
                     i.PartyGroupKey.Equals(targetGroupKey, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(i => i.IsCollected ? 2 : (i.IsDelivered ? 0 : 1))
                .ThenByDescending(i => i.SaleItem.BillDate)
                .ToList();
        }, ct).ConfigureAwait(false);
    }

    private List<SaleDocumentTrackingItem> BuildDocumentTrackingItems(
        Workbook wb,
        PartyRuleBook rules,
        SalesFilter filter,
        bool includeNotRequired = false)
    {
        var baseSales = ApplySalesFilters(wb.Sales, new SalesFilter
        {
            SearchText = filter.SearchText,
            DateFrom = filter.DateFrom,
            DateTo = filter.DateTo,
            PartyName = filter.PartyName,
            PartyId = filter.PartyId,
            SalespersonId = filter.SalespersonId
        });

        var cutoffDate = DateTime.Today.AddMonths(-1);
        var items = new List<SaleDocumentTrackingItem>();
        foreach (var sale in baseSales)
        {
            var resolved = rules.ResolveRequirement(sale);
            if (!includeNotRequired && resolved.Mode == DocumentRequirementMode.NotRequired)
                continue;

            var hasPo = !string.IsNullOrWhiteSpace(sale.PoNumber);
            var hasGrn = sale.HasGrnRecorded;
            var poOk = !resolved.Mode.RequiresPo() || hasPo;
            var grnOk = !resolved.Mode.RequiresGrn() || hasGrn;
            var isCollected = resolved.Mode != DocumentRequirementMode.NotRequired && poOk && grnOk;
            var isDelivered = sale.DeliveryStatus == DeliveryStatus.Delivered;
            var billDate = sale.BillDate.Date;
            var isOld = billDate.Year >= 2000 && billDate < cutoffDate;
            var ageDays = billDate.Year >= 2000 ? Math.Max(0, (int)(DateTime.Today - billDate).TotalDays) : 0;

            string missingSummary;
            if (resolved.Mode == DocumentRequirementMode.NotRequired)
                missingSummary = hasGrn || hasPo ? "Optional Recorded" : "Optional";
            else if (isCollected)
                missingSummary = "Complete";
            else if (!poOk && !grnOk)
                missingSummary = "Needs PO & GRN";
            else if (!poOk)
                missingSummary = "Needs PO";
            else
                missingSummary = "Needs GRN";

            var spObj = !string.IsNullOrWhiteSpace(sale.SalespersonId)
                ? _aliasService.GetSalespersonById(sale.SalespersonId)
                : null;
            var spDisplay = spObj?.DisplayWithId
                            ?? (string.IsNullOrWhiteSpace(sale.SalespersonRaw) ? sale.SalespersonId : sale.SalespersonRaw);

            items.Add(new SaleDocumentTrackingItem(
                sale,
                resolved.Mode,
                resolved.AppliedScope,
                resolved.PartyParts.GroupKey,
                resolved.PartyParts.GroupDisplayName,
                resolved.PartyParts.LocationKey,
                resolved.PartyParts.LocationDisplay,
                isDelivered,
                hasPo,
                hasGrn,
                isCollected,
                spDisplay ?? string.Empty,
                missingSummary,
                isOld,
                ageDays));
        }

        return items;
    }

    private async Task<OperationResult> MutatePartyRuleBookAsync(
        Action<PartyRuleBook> mutate,
        string? actingUsername,
        string successMessage,
        CancellationToken ct)
    {
        await EnsureCustomMetadataLoadedAsync(ct);

        PartyRuleBook snapshot;
        await _syncGate.WaitAsync(ct);
        try
        {
            _partyRuleBook ??= PartyRuleBook.CreateDefault();
            mutate(_partyRuleBook);
            _partyRuleBook.UpdatedAtUtc = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(actingUsername))
                _partyRuleBook.UpdatedBy = actingUsername.Trim();

            await SaveJsonObjectAsync(_partyRulesPath, _partyRuleBook, ct);
            Preferences.Default.Set(Constants.PartyRulesPendingSyncPrefKey, true);
            snapshot = _partyRuleBook;
            BumpDataVersion();
        }
        finally
        {
            _syncGate.Release();
        }

        var synced = false;
        if (_cloudHub is { IsConfigured: true })
        {
            var pushed = await _cloudHub.SavePartyRulesAsync(snapshot, ct);
            if (pushed.Success)
            {
                Preferences.Default.Set(Constants.PartyRulesPendingSyncPrefKey, false);
                synced = true;
            }
        }

        return OperationResult.Ok(synced
            ? $"{successMessage} Synced to Google Drive Hub for all salesmen."
            : successMessage);
    }

    private DateTime _lastPartyRulesPullUtc = DateTime.MinValue;

    private Task<PartyRuleBook?> TryQuickPullPartyRulesAsync(CancellationToken ct)
    {
        if (_cloudHub is not { IsConfigured: true })
            return Task.FromResult(_partyRuleBook);

        // If local rules are already loaded, return immediately and coalesce background sync
        // every 2 minutes instead of stalling screen transitions on network round-trips.
        if (_partyRuleBook != null)
        {
            if ((DateTime.UtcNow - _lastPartyRulesPullAttemptUtc) >= BackgroundMetadataSyncCooldown &&
                Interlocked.CompareExchange(ref _partyRulesBackgroundSyncRunning, 1, 0) == 0)
            {
                _lastPartyRulesPullAttemptUtc = DateTime.UtcNow;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var bgCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                        await SyncPartyRuleBookWithCloudAsync(pushIfNeeded: false, bgCts.Token);
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _partyRulesBackgroundSyncRunning, 0);
                    }
                });
            }

            return Task.FromResult<PartyRuleBook?>(_partyRuleBook);
        }

        _lastPartyRulesPullAttemptUtc = DateTime.UtcNow;
        return SyncPartyRuleBookWithCloudAsync(pushIfNeeded: false, ct);
    }

    private async Task<PartyRuleBook?> SyncPartyRuleBookWithCloudAsync(bool pushIfNeeded, CancellationToken ct)
    {
        if (_cloudHub is not { IsConfigured: true })
            return _partyRuleBook;

        _lastPartyRulesPullAttemptUtc = DateTime.UtcNow;
        try
        {
            var hasPending = Preferences.Default.Get(Constants.PartyRulesPendingSyncPrefKey, false);
            var local = _partyRuleBook ?? PartyRuleBook.CreateDefault();

            CloudPartyRulesResult remote;
            if (pushIfNeeded || hasPending)
            {
                remote = await _cloudHub.SavePartyRulesAsync(local, ct);
                if (remote.Success)
                    Preferences.Default.Set(Constants.PartyRulesPendingSyncPrefKey, false);
            }
            else
            {
                remote = await _cloudHub.GetPartyRulesAsync(ct);
                if (remote.Success && remote.Rules == null)
                {
                    remote = await _cloudHub.SavePartyRulesAsync(local, ct);
                }
            }

            if (!remote.Success || remote.Rules == null)
                return local;

            _lastPartyRulesPullUtc = DateTime.UtcNow;

            if (remote.Rules.UpdatedAtUtc > local.UpdatedAtUtc)
            {
                await _syncGate.WaitAsync(ct);
                try
                {
                    _partyRuleBook = remote.Rules;
                    await SaveJsonObjectAsync(_partyRulesPath, _partyRuleBook, ct);
                    BumpDataVersion();
                }
                finally
                {
                    _syncGate.Release();
                }
            }

            return _partyRuleBook;
        }
        catch (Exception ex)
        {
            Logger.Warning($"Party rule book sync skipped (using local rules): {ex.Message}");
            return _partyRuleBook;
        }
    }

    // =========================================================================
    // Duplicate Cleanup & Admin Data Retention Policy (>= 1 Month; Compress/Delete)
    // =========================================================================

    private DateTime _lastRetentionPullUtc = DateTime.MinValue;

    public async Task<DataRetentionPolicy> GetRetentionPolicyAsync(CancellationToken ct = default)
    {
        await EnsureCustomMetadataLoadedAsync(ct).ConfigureAwait(false);

        if (_cloudHub is { IsConfigured: true })
        {
            if (_retentionPolicy == null)
            {
                _lastRetentionPullAttemptUtc = DateTime.UtcNow;
                var synced = await SyncRetentionPolicyWithCloudAsync(pushIfNeeded: false, ct).ConfigureAwait(false);
                if (synced != null)
                    return synced;
            }
            else if ((DateTime.UtcNow - _lastRetentionPullAttemptUtc) >= BackgroundMetadataSyncCooldown &&
                     Interlocked.CompareExchange(ref _retentionBackgroundSyncRunning, 1, 0) == 0)
            {
                _lastRetentionPullAttemptUtc = DateTime.UtcNow;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var bgCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                        await SyncRetentionPolicyWithCloudAsync(pushIfNeeded: false, bgCts.Token);
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _retentionBackgroundSyncRunning, 0);
                    }
                });
            }
        }

        return _retentionPolicy ??= DataRetentionPolicy.CreateDefault();
    }

    public async Task<OperationResult> UpdateRetentionPolicyAsync(
        int retentionMonths,
        DataRetentionAction action,
        bool removeDuplicatesOnMerge,
        string? actingUsername = null,
        CancellationToken ct = default)
    {
        if (retentionMonths < DataRetentionPolicy.MinimumRetentionMonths)
        {
            return OperationResult.Fail(
                $"Retention period cannot be less than {DataRetentionPolicy.MinimumRetentionMonths} month.");
        }

        if (retentionMonths > DataRetentionPolicy.MaximumRetentionMonths)
        {
            return OperationResult.Fail(
                $"Retention period cannot exceed {DataRetentionPolicy.MaximumRetentionMonths} months.");
        }

        await EnsureCustomMetadataLoadedAsync(ct);

        DataRetentionPolicy snapshot;
        await _syncGate.WaitAsync(ct);
        try
        {
            _retentionPolicy ??= DataRetentionPolicy.CreateDefault();
            _retentionPolicy.RetentionMonths = retentionMonths;
            _retentionPolicy.Action = action;
            _retentionPolicy.RemoveDuplicatesOnMerge = removeDuplicatesOnMerge;
            _retentionPolicy.UpdatedAtUtc = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(actingUsername))
                _retentionPolicy.UpdatedBy = actingUsername.Trim();

            await SaveJsonObjectAsync(_retentionPolicyPath, _retentionPolicy, ct);
            Preferences.Default.Set(Constants.RetentionPolicyPendingSyncPrefKey, true);
            snapshot = _retentionPolicy;
            BumpDataVersion();
        }
        finally
        {
            _syncGate.Release();
        }

        var synced = false;
        if (_cloudHub is { IsConfigured: true })
        {
            var pushed = await _cloudHub.SaveRetentionPolicyAsync(snapshot, ct);
            if (pushed.Success)
            {
                Preferences.Default.Set(Constants.RetentionPolicyPendingSyncPrefKey, false);
                synced = true;
            }
        }

        var actionText = action == DataRetentionAction.Compress
            ? "Compress Archive (.json.gz)"
            : "Delete Permanently";
        return OperationResult.Ok(synced
            ? $"Retention policy updated ({retentionMonths} month(s), {actionText}) and synced."
            : $"Retention policy updated ({retentionMonths} month(s), {actionText}).");
    }

    public async Task<RetentionExecutionResult> RunDeduplicationAndRetentionAsync(
        bool syncToCloud = true,
        CancellationToken ct = default)
    {
        try
        {
            await EnsureCustomMetadataLoadedAsync(ct);
            var policy = await GetRetentionPolicyAsync(ct);
            var bakedDeltaIds = new List<string>();

            var wb = (syncToCloud && _cloudHub is { IsConfigured: true })
                ? await BuildExistingSnapshotForMergeAsync(bakedDeltaIds, ct)
                : await GetWorkbookAsync(ct);

            if (wb == null)
            {
                return new RetentionExecutionResult
                {
                    Success = false,
                    ErrorMessage = "No active workbook loaded to deduplicate or apply retention."
                };
            }

            int dupesRemoved = WorkbookMergeHelper.DeduplicateWorkbook(wb);
            var result = await ApplyRetentionAndArchiveInternalAsync(
                wb,
                policy,
                syncArchiveToCloud: syncToCloud,
                ct);

            if (dupesRemoved > 0 || result.TotalRetentionAffected > 0)
            {
                var updatedBytes = await Task.Run(() => WorkbookMergeHelper.SerializeToXlsxBytes(wb), ct);
                var currentName = Preferences.Default.Get(Constants.UploadedWorkbookNamePrefKey, string.Empty);
                var targetName = string.IsNullOrWhiteSpace(currentName)
                    ? "Sri_Indira_Cleaned_Sales_Register.xlsx"
                    : currentName;

                if (syncToCloud && _cloudHub is { IsConfigured: true })
                {
                    using var uploadMs = new MemoryStream(updatedBytes, writable: false);
                    var upload = await _cloudHub.UploadWorkbookAsync(
                        uploadMs,
                        targetName,
                        replaceExisting: false,
                        bakedDeltaIds: bakedDeltaIds,
                        ct: ct);

                    if (!upload.Success)
                    {
                        return new RetentionExecutionResult
                        {
                            Success = false,
                            ErrorMessage = $"Local cleanup done, but cloud upload failed: {upload.ErrorMessage}"
                        };
                    }

                    Preferences.Default.Set(Constants.CloudWorkbookVersionPrefKey, upload.Version ?? string.Empty);
                    Preferences.Default.Set(Constants.CloudWorkbookUpdatedUtcPrefKey, upload.UpdatedUtc?.ToString("O") ?? string.Empty);
                    Preferences.Default.Set(Constants.UploadedWorkbookNamePrefKey, targetName);
                }

                await RetireLocalPendingDeltasAsync(clearAll: false, bakedDeltaIds, ct);

                var uploadedPath = Path.Combine(FileSystem.AppDataDirectory, Constants.UploadedWorkbookFileName);
                await File.WriteAllBytesAsync(uploadedPath, updatedBytes, ct);
                await CommitParsedWorkbookAsync(wb, saveCloudBase: true, mergeOutput: null, dupesRemoved, result, ct);
            }

            var actionVerb = policy.Action == DataRetentionAction.Compress ? "Compressed" : "Deleted";
            var summaryMsg = dupesRemoved == 0 && result.TotalRetentionAffected == 0
                ? $"No duplicates found and no rows older than {policy.GetEffectiveMonths()} month(s)."
                : $"Cleanup complete: {dupesRemoved:N0} duplicate(s) removed · {actionVerb} {result.AffectedSalesCount:N0} sales, {result.AffectedReturnsCount:N0} returns, {result.AffectedAmendmentsCount:N0} amendments (> {policy.GetEffectiveMonths()}m).";

            return new RetentionExecutionResult
            {
                Success = true,
                Message = summaryMsg,
                DuplicatesRemovedCount = dupesRemoved,
                AffectedSalesCount = result.AffectedSalesCount,
                AffectedReturnsCount = result.AffectedReturnsCount,
                AffectedAmendmentsCount = result.AffectedAmendmentsCount,
                ActionApplied = policy.Action,
                RetentionMonths = policy.GetEffectiveMonths(),
                ArchiveSummary = result.ArchiveSummary
            };
        }
        catch (Exception ex)
        {
            Logger.Error("RunDeduplicationAndRetentionAsync failed", ex);
            return new RetentionExecutionResult
            {
                Success = false,
                ErrorMessage = $"Retention cleanup failed: {ex.Message}"
            };
        }
    }

    public async Task<RetentionArchiveSummary> GetRetentionArchiveSummaryAsync(CancellationToken ct = default)
    {
        var localSummary = await LoadJsonObjectAsync<RetentionArchiveSummary>(_retentionArchiveSummaryPath, ct).ConfigureAwait(false);
        if (localSummary != null && File.Exists(_retentionArchivePath))
        {
            localSummary.ArchiveFilePath = _retentionArchivePath;
            return localSummary;
        }

        if (_cloudHub is { IsConfigured: true } &&
            (DateTime.UtcNow - _lastArchivePullAttemptUtc) >= BackgroundMetadataSyncCooldown)
        {
            _lastArchivePullAttemptUtc = DateTime.UtcNow;
            using var quickCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            quickCts.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                var cloudArchive = await _cloudHub.GetRetentionArchiveAsync(quickCts.Token).ConfigureAwait(false);
                if (cloudArchive.Success && cloudArchive.HasArchive && cloudArchive.ArchiveGzipBytes != null)
                {
                    var built = await Task.Run(async () =>
                    {
                        var decompressed = WorkbookMergeHelper.DecompressWorkbookArchive(cloudArchive.ArchiveGzipBytes);
                        if (decompressed == null)
                            return null;
                        await File.WriteAllBytesAsync(_retentionArchivePath, cloudArchive.ArchiveGzipBytes, ct);
                        var summary = BuildArchiveSummary(decompressed, cloudArchive.ArchiveGzipBytes.LongLength, uncompressedBytes: 0);
                        await SaveJsonObjectAsync(_retentionArchiveSummaryPath, summary, ct);
                        return summary;
                    }, ct).ConfigureAwait(false);
                    if (built != null)
                        return built;
                }
            }
            catch (Exception ex)
            {
                Logger.Warning($"Archive summary cloud check skipped: {ex.Message}");
            }
        }

        return new RetentionArchiveSummary();
    }

    public async Task<ReportExportResult> ExportCompressedArchiveAsync(CancellationToken ct = default)
    {
        try
        {
            byte[]? gzipBytes = null;
            if (File.Exists(_retentionArchivePath))
            {
                gzipBytes = await File.ReadAllBytesAsync(_retentionArchivePath, ct);
            }
            else if (_cloudHub is { IsConfigured: true })
            {
                var cloud = await _cloudHub.GetRetentionArchiveAsync(ct);
                if (cloud.Success && cloud.HasArchive && cloud.ArchiveGzipBytes != null)
                {
                    gzipBytes = cloud.ArchiveGzipBytes;
                    await File.WriteAllBytesAsync(_retentionArchivePath, gzipBytes, ct);
                }
            }

            if (gzipBytes == null || gzipBytes.Length == 0)
            {
                return new ReportExportResult
                {
                    Success = false,
                    ErrorMessage = "No compressed archive exists yet."
                };
            }

            var archiveWb = WorkbookMergeHelper.DecompressWorkbookArchive(gzipBytes);
            if (archiveWb == null)
            {
                return new ReportExportResult
                {
                    Success = false,
                    ErrorMessage = "Could not decompress archived ledger data."
                };
            }

            var xlsxBytes = await Task.Run(() => WorkbookMergeHelper.SerializeToXlsxBytes(archiveWb), ct);
            if (_reportExport != null)
                return await _reportExport.ExportWorkbookArchiveAsync(xlsxBytes, "SriIndira_CompressedArchive", ct);

            var fallbackPath = Path.Combine(FileSystem.CacheDirectory, $"SriIndira_CompressedArchive_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx");
            await File.WriteAllBytesAsync(fallbackPath, xlsxBytes, ct);
            return new ReportExportResult
            {
                Success = true,
                FilePath = fallbackPath,
                FileName = Path.GetFileName(fallbackPath),
                Message = $"Exported archive to {fallbackPath}"
            };
        }
        catch (Exception ex)
        {
            Logger.Error("ExportCompressedArchiveAsync failed", ex);
            return new ReportExportResult
            {
                Success = false,
                ErrorMessage = $"Failed to export archive: {ex.Message}"
            };
        }
    }

    public async Task<OperationResult> DeleteCompressedArchiveAsync(CancellationToken ct = default)
    {
        try
        {
            if (File.Exists(_retentionArchivePath))
                File.Delete(_retentionArchivePath);
            if (File.Exists(_retentionArchiveSummaryPath))
                File.Delete(_retentionArchiveSummaryPath);

            await Task.CompletedTask;
            return OperationResult.Ok("Local compressed archive deleted.");
        }
        catch (Exception ex)
        {
            Logger.Error("DeleteCompressedArchiveAsync failed", ex);
            return OperationResult.Fail($"Could not delete local archive: {ex.Message}");
        }
    }

    private async Task<RetentionExecutionResult> ApplyRetentionAndArchiveInternalAsync(
        Workbook workbook,
        DataRetentionPolicy policy,
        bool syncArchiveToCloud,
        CancellationToken ct)
    {
        int effectiveMonths = policy.GetEffectiveMonths();
        var cutoff = DateTime.Today.AddMonths(-effectiveMonths);

        var (retained, expired) = WorkbookMergeHelper.PartitionByRetention(workbook, cutoff);
        int affectedSales = expired.Sales.Count;
        int affectedReturns = expired.Returns.Count;
        int affectedAmendments = expired.Amendments.Count;
        int totalAffected = affectedSales + affectedReturns + affectedAmendments;

        if (totalAffected == 0)
        {
            var currentSummary = await LoadJsonObjectAsync<RetentionArchiveSummary>(_retentionArchiveSummaryPath, ct);
            return new RetentionExecutionResult
            {
                Success = true,
                ActionApplied = policy.Action,
                RetentionMonths = effectiveMonths,
                ArchiveSummary = currentSummary
            };
        }

        workbook.Sales = retained.Sales;
        workbook.Returns = retained.Returns;
        workbook.Amendments = retained.Amendments;

        RetentionArchiveSummary? summary = null;
        if (policy.Action == DataRetentionAction.Compress)
        {
            Workbook? existingArchive = null;
            if (File.Exists(_retentionArchivePath))
            {
                var bytes = await File.ReadAllBytesAsync(_retentionArchivePath, ct);
                existingArchive = WorkbookMergeHelper.DecompressWorkbookArchive(bytes);
            }
            else if (_cloudHub is { IsConfigured: true })
            {
                var remoteArchive = await _cloudHub.GetRetentionArchiveAsync(ct);
                if (remoteArchive.Success && remoteArchive.HasArchive && remoteArchive.ArchiveGzipBytes != null)
                    existingArchive = WorkbookMergeHelper.DecompressWorkbookArchive(remoteArchive.ArchiveGzipBytes);
            }

            var mergedArchive = existingArchive != null
                ? WorkbookMergeHelper.MergeWorkbooks(existingArchive, expired, deduplicate: true).MergedWorkbook
                : expired;
            WorkbookMergeHelper.DeduplicateWorkbook(mergedArchive);

            var compressedBytes = WorkbookMergeHelper.CompressWorkbookArchive(mergedArchive, out var rawBytes);
            await File.WriteAllBytesAsync(_retentionArchivePath, compressedBytes, ct);

            summary = BuildArchiveSummary(mergedArchive, compressedBytes.LongLength, rawBytes);
            await SaveJsonObjectAsync(_retentionArchiveSummaryPath, summary, ct);

            if (syncArchiveToCloud && _cloudHub is { IsConfigured: true })
                await _cloudHub.SaveRetentionArchiveAsync(compressedBytes, ct);
        }

        return new RetentionExecutionResult
        {
            Success = true,
            AffectedSalesCount = affectedSales,
            AffectedReturnsCount = affectedReturns,
            AffectedAmendmentsCount = affectedAmendments,
            ActionApplied = policy.Action,
            RetentionMonths = effectiveMonths,
            ArchiveSummary = summary
        };
    }

    private RetentionArchiveSummary BuildArchiveSummary(Workbook archive, long compressedBytes, long uncompressedBytes)
    {
        var allDates = archive.Sales.Select(s => s.BillDate)
            .Concat(archive.Returns.Select(r => r.BillDate))
            .Concat(archive.Amendments.Select(a => a.BillDate))
            .Where(d => d.Year >= 2000)
            .ToList();

        return new RetentionArchiveSummary
        {
            ArchivedSalesCount = archive.Sales.Count,
            ArchivedReturnsCount = archive.Returns.Count,
            ArchivedAmendmentsCount = archive.Amendments.Count,
            OldestBillDate = allDates.Count > 0 ? allDates.Min() : null,
            NewestBillDate = allDates.Count > 0 ? allDates.Max() : null,
            CompressedBytes = compressedBytes,
            UncompressedBytes = uncompressedBytes,
            LastRunAtUtc = DateTime.UtcNow,
            ArchiveFilePath = _retentionArchivePath
        };
    }

    private async Task<DataRetentionPolicy?> SyncRetentionPolicyWithCloudAsync(bool pushIfNeeded, CancellationToken ct)
    {
        if (_cloudHub is not { IsConfigured: true })
            return _retentionPolicy;

        _lastRetentionPullAttemptUtc = DateTime.UtcNow;
        try
        {
            var hasPending = Preferences.Default.Get(Constants.RetentionPolicyPendingSyncPrefKey, false);
            var local = _retentionPolicy ?? DataRetentionPolicy.CreateDefault();

            CloudRetentionPolicyResult remote;
            if (pushIfNeeded || hasPending)
            {
                remote = await _cloudHub.SaveRetentionPolicyAsync(local, ct);
                if (remote.Success)
                    Preferences.Default.Set(Constants.RetentionPolicyPendingSyncPrefKey, false);
            }
            else
            {
                remote = await _cloudHub.GetRetentionPolicyAsync(ct);
                if (remote.Success && remote.Policy == null)
                    remote = await _cloudHub.SaveRetentionPolicyAsync(local, ct);
            }

            if (!remote.Success || remote.Policy == null)
                return local;

            _lastRetentionPullUtc = DateTime.UtcNow;

            if (remote.Policy.RetentionMonths < DataRetentionPolicy.MinimumRetentionMonths)
                remote.Policy.RetentionMonths = DataRetentionPolicy.MinimumRetentionMonths;

            if (remote.Policy.UpdatedAtUtc > local.UpdatedAtUtc)
            {
                await _syncGate.WaitAsync(ct);
                try
                {
                    _retentionPolicy = remote.Policy;
                    await SaveJsonObjectAsync(_retentionPolicyPath, _retentionPolicy, ct);
                    BumpDataVersion();
                }
                finally
                {
                    _syncGate.Release();
                }
            }

            return _retentionPolicy;
        }
        catch (Exception ex)
        {
            Logger.Warning($"Retention policy sync skipped (using local policy): {ex.Message}");
            return _retentionPolicy;
        }
    }

    public async Task<OperationResult> SaveBillImagesAsync(
        string billRefNo,
        DateTime billDate,
        string recordKind,
        IReadOnlyList<StagedBillImage> stagedImages,
        string? partyId = null,
        string? partyName = null,
        string? salespersonId = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(billRefNo))
            return OperationResult.Fail("Bill Reference No is required to attach images.");

        if (stagedImages == null || stagedImages.Count == 0)
            return OperationResult.Ok("No images to attach.");

        var cleanRef = billRefNo.Trim();
        var cleanKind = string.IsNullOrWhiteSpace(recordKind) ? BillRecordKind.Sale : recordKind.Trim();
        var billKey = BillImageAttachment.BuildBillKey(cleanRef, billDate);

        string uploadedBy = "User";
        string uploadedRole = "Salesperson";
        if (_sessionService != null)
        {
            try
            {
                var session = await _sessionService.RestoreSessionAsync();
                if (session != null)
                {
                    uploadedBy = !string.IsNullOrWhiteSpace(session.FullName) ? session.FullName : session.Username;
                    uploadedRole = session.Role == Role.Admin ? "Admin" : "Salesperson";
                }
            }
            catch
            {
                // Keep default metadata when session lookup is unavailable.
            }
        }

        await _imagesGate.WaitAsync(ct);
        var savedEntries = new List<BillImageAttachment>(stagedImages.Count);
        try
        {
            Directory.CreateDirectory(_billImagesCacheDir);
            var index = await LoadBillImagesIndexLockedAsync(ct);

            foreach (var staged in stagedImages)
            {
                if (staged.CompressedPayload == null || staged.CompressedPayload.Length == 0)
                    continue;

                var id = string.IsNullOrWhiteSpace(staged.LocalId) ? Guid.NewGuid().ToString("N") : staged.LocalId;
                var cachePath = GetBillImageCachePath(id);
                await File.WriteAllBytesAsync(cachePath, staged.CompressedPayload, ct);

                var entry = new BillImageAttachment
                {
                    Id = id,
                    BillKey = billKey,
                    BillRefNo = cleanRef,
                    BillDate = billDate,
                    RecordKind = cleanKind,
                    Category = staged.Category,
                    FileName = staged.FileName,
                    ContentType = staged.ContentType,
                    OriginalBytes = staged.OriginalBytes,
                    CompressedBytes = staged.CompressedPayload.Length,
                    CreatedAtUtc = DateTime.UtcNow,
                    UploadedBy = uploadedBy,
                    UploadedByRole = uploadedRole,
                    PartyId = partyId?.Trim() ?? string.Empty,
                    PartyName = partyName?.Trim() ?? string.Empty,
                    SalespersonId = salespersonId?.Trim().ToUpperInvariant() ?? string.Empty,
                    IsPendingUpload = true
                };

                index.RemoveAll(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
                index.Insert(0, entry);
                savedEntries.Add(entry);
            }

            await SaveJsonListAsync(_billImagesIndexPath, index, ct);
        }
        finally
        {
            _imagesGate.Release();
        }

        if (savedEntries.Count == 0)
            return OperationResult.Fail("No valid compressed image payload was found.");

        int uploadedToCloud = 0;
        if (_cloudHub is { IsConfigured: true })
        {
            await SyncBillImagesWithCloudAsync(pushPending: true, ct);
            uploadedToCloud = savedEntries.Count(e => !e.IsPendingUpload);
        }

        if (_cloudHub is { IsConfigured: true } && uploadedToCloud == savedEntries.Count)
            return OperationResult.Ok($"{savedEntries.Count} compressed image(s) uploaded to Google Drive Hub.");

        if (_cloudHub is { IsConfigured: true } && uploadedToCloud < savedEntries.Count)
            return OperationResult.Ok($"{savedEntries.Count} compressed image(s) saved locally ({uploadedToCloud} synced; rest queued for Central Hub).");

        return OperationResult.Ok($"{savedEntries.Count} compressed image(s) saved locally.");
    }

    public async Task<IReadOnlyList<BillImageAttachment>> GetBillImagesForRecordAsync(
        string billRefNo,
        DateTime billDate,
        string? recordKind = null,
        bool allowRemoteRefresh = true,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(billRefNo))
            return Array.Empty<BillImageAttachment>();

        if (allowRemoteRefresh &&
            _cloudHub is { IsConfigured: true } &&
            (DateTime.UtcNow - _lastImagesIndexSyncUtc) > TimeSpan.FromSeconds(12))
        {
            await SyncBillImagesWithCloudAsync(pushPending: true, ct);
        }

        var cleanRef = billRefNo.Trim().ToUpperInvariant();
        var targetKey = BillImageAttachment.BuildBillKey(cleanRef, billDate);
        var cleanKind = string.IsNullOrWhiteSpace(recordKind) ? null : recordKind.Trim();

        await _imagesGate.WaitAsync(ct);
        try
        {
            var index = await LoadBillImagesIndexLockedAsync(ct);
            return index
                .Where(img =>
                {
                    if (cleanKind != null &&
                        !string.IsNullOrWhiteSpace(img.RecordKind) &&
                        !string.Equals(img.RecordKind, cleanKind, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    if (!string.IsNullOrWhiteSpace(img.BillKey) && billDate.Year >= 1900)
                    {
                        if (string.Equals(img.BillKey, targetKey, StringComparison.OrdinalIgnoreCase))
                            return true;
                        // Fallback if date had no component when uploaded vs full date.
                        if (!img.BillKey.Contains('|') &&
                            string.Equals(img.BillRefNo?.Trim(), cleanRef, StringComparison.OrdinalIgnoreCase))
                            return true;
                        return false;
                    }

                    return string.Equals(img.BillRefNo?.Trim(), cleanRef, StringComparison.OrdinalIgnoreCase);
                })
                .OrderByDescending(i => i.CreatedAtUtc)
                .ToList();
        }
        finally
        {
            _imagesGate.Release();
        }
    }

    public async Task<BillImageOpenResult> OpenAndDecompressBillImageAsync(
        BillImageAttachment image,
        CancellationToken ct = default)
    {
        if (image == null || string.IsNullOrWhiteSpace(image.Id))
            return new BillImageOpenResult { Success = false, ErrorMessage = "Image reference is missing." };

        try
        {
            Directory.CreateDirectory(_billImagesCacheDir);
            var cachePath = GetBillImageCachePath(image.Id);
            byte[]? compressed = null;

            if (File.Exists(cachePath))
                compressed = await File.ReadAllBytesAsync(cachePath, ct);

            if ((compressed == null || compressed.Length == 0) && _cloudHub is { IsConfigured: true })
            {
                var remote = await _cloudHub.GetBillImageAsync(image.Id, image.DriveFileId, ct);
                if (!remote.Success || remote.CompressedBytes == null || remote.CompressedBytes.Length == 0)
                {
                    return new BillImageOpenResult
                    {
                        Success = false,
                        ErrorMessage = remote.ErrorMessage ?? "Could not download compressed image from Central Hub."
                    };
                }

                compressed = remote.CompressedBytes;
                await File.WriteAllBytesAsync(cachePath, compressed, ct);
            }

            if (compressed == null || compressed.Length == 0)
            {
                return new BillImageOpenResult
                {
                    Success = false,
                    ErrorMessage = "Compressed image file was not found on this device or Central Hub."
                };
            }

            var rawBytes = await Task.Run(() => BillImageCompressionHelper.DecompressImage(compressed), ct);
            if (rawBytes.Length == 0)
            {
                return new BillImageOpenResult
                {
                    Success = false,
                    ErrorMessage = "Image decompression returned empty data."
                };
            }

            return new BillImageOpenResult
            {
                Success = true,
                ImageBytes = rawBytes,
                ContentType = string.IsNullOrWhiteSpace(image.ContentType) ? "image/jpeg" : image.ContentType
            };
        }
        catch (Exception ex)
        {
            Logger.Warning($"Failed opening/decompressing bill image {image.Id}: {ex.Message}");
            return new BillImageOpenResult
            {
                Success = false,
                ErrorMessage = $"Failed to open image: {ex.Message}"
            };
        }
    }

    public async Task<OperationResult> DeleteBillImageAsync(
        BillImageAttachment image,
        CancellationToken ct = default)
    {
        if (image == null || string.IsNullOrWhiteSpace(image.Id))
            return OperationResult.Fail("Image reference is missing.");

        if (_cloudHub is { IsConfigured: true } && !image.IsPendingUpload)
        {
            var cloudRes = await _cloudHub.DeleteBillImageAsync(image.Id, image.DriveFileId, ct);
            if (!cloudRes.Success)
                return cloudRes;
        }

        await _imagesGate.WaitAsync(ct);
        try
        {
            var index = await LoadBillImagesIndexLockedAsync(ct);
            index.RemoveAll(x => string.Equals(x.Id, image.Id, StringComparison.OrdinalIgnoreCase));
            await SaveJsonListAsync(_billImagesIndexPath, index, ct);

            var cachePath = GetBillImageCachePath(image.Id);
            if (File.Exists(cachePath))
                File.Delete(cachePath);
        }
        finally
        {
            _imagesGate.Release();
        }

        return OperationResult.Ok("Image removed.");
    }

    private async Task SyncBillImagesWithCloudAsync(bool pushPending, CancellationToken ct)
    {
        if (_cloudHub is not { IsConfigured: true })
            return;

        try
        {
            if (pushPending)
            {
                List<BillImageAttachment> pending;
                await _imagesGate.WaitAsync(ct);
                try
                {
                    pending = (await LoadBillImagesIndexLockedAsync(ct))
                        .Where(x => x.IsPendingUpload)
                        .ToList();
                }
                finally
                {
                    _imagesGate.Release();
                }

                foreach (var item in pending)
                {
                    var cachePath = GetBillImageCachePath(item.Id);
                    if (!File.Exists(cachePath))
                        continue;

                    var compressed = await File.ReadAllBytesAsync(cachePath, ct);
                    var upload = await _cloudHub.UploadBillImageAsync(item, compressed, ct);
                    if (!upload.Success)
                        continue;

                    await _imagesGate.WaitAsync(ct);
                    try
                    {
                        var index = await LoadBillImagesIndexLockedAsync(ct);
                        var target = index.FirstOrDefault(x => string.Equals(x.Id, item.Id, StringComparison.OrdinalIgnoreCase));
                        if (target != null)
                        {
                            target.IsPendingUpload = false;
                            target.DriveFileId = upload.Image?.DriveFileId ?? target.DriveFileId;
                            item.IsPendingUpload = false;
                            item.DriveFileId = target.DriveFileId;
                            await SaveJsonListAsync(_billImagesIndexPath, index, ct);
                        }
                    }
                    finally
                    {
                        _imagesGate.Release();
                    }
                }
            }

            var remote = await _cloudHub.GetBillImagesIndexAsync(ct);
            if (!remote.Success)
                return;

            _lastImagesIndexSyncUtc = DateTime.UtcNow;

            await _imagesGate.WaitAsync(ct);
            try
            {
                var local = await LoadBillImagesIndexLockedAsync(ct);
                var merged = new Dictionary<string, BillImageAttachment>(StringComparer.OrdinalIgnoreCase);

                foreach (var img in remote.Images)
                {
                    if (!string.IsNullOrWhiteSpace(img.Id))
                    {
                        img.IsPendingUpload = false;
                        merged[img.Id] = img;
                    }
                }

                foreach (var img in local)
                {
                    if (string.IsNullOrWhiteSpace(img.Id))
                        continue;

                    if (!merged.ContainsKey(img.Id) && img.IsPendingUpload)
                        merged[img.Id] = img;
                }

                _billImagesIndex = merged.Values.OrderByDescending(i => i.CreatedAtUtc).ToList();
                await SaveJsonListAsync(_billImagesIndexPath, _billImagesIndex, ct);
            }
            finally
            {
                _imagesGate.Release();
            }
        }
        catch (Exception ex)
        {
            Logger.Warning($"Bill image index sync skipped (using local cache): {ex.Message}");
        }
    }

    private async Task<List<BillImageAttachment>> LoadBillImagesIndexLockedAsync(CancellationToken ct)
    {
        if (_billImagesIndex != null)
            return _billImagesIndex;

        _billImagesIndex = await LoadJsonListAsync<BillImageAttachment>(_billImagesIndexPath, ct);
        return _billImagesIndex;
    }

    private string GetBillImageCachePath(string imageId) =>
        Path.Combine(_billImagesCacheDir, $"img_{imageId.Trim()}.simimg.gz");
}
