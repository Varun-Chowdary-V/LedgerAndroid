namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;
using System;
using System.Collections.Generic;
using System.Linq;

public sealed class SalesService : ISalesService
{
    private readonly IMailService _mailService;
    private readonly IWorkbookParser _parser;
    private readonly IWorkbookValidator _validator;
    private readonly ICacheService _cacheService;
    private readonly IAliasService _aliasService;
    private Workbook? _cachedWorkbook;
    private readonly List<Party> _customParties = new();

    public SalesService(
        IMailService mailService,
        IWorkbookParser parser,
        IWorkbookValidator validator,
        ICacheService cacheService,
        IAliasService aliasService)
    {
        _mailService = mailService;
        _parser = parser;
        _validator = validator;
        _cacheService = cacheService;
        _aliasService = aliasService;
    }

    private async Task<Workbook> GetWorkbookAsync(CancellationToken ct)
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

    /// <summary>Ensures valid, trimmed SalespersonIds and deterministic PartyIds for all records in the workbook.</summary>
    private static void EnsureIds(Workbook wb)
    {
        foreach (var sale in wb.Sales)
        {
            if (string.IsNullOrWhiteSpace(sale.SalespersonId))
                sale.SalespersonId = IdGenerator.ExtractSalespersonId(sale.SalespersonRaw);
            else
                sale.SalespersonId = sale.SalespersonId.Trim().ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(sale.PartyId))
                sale.PartyId = IdGenerator.GeneratePartyId(sale.PartyName);
        }

        foreach (var sale in wb.SalesHistory)
        {
            if (string.IsNullOrWhiteSpace(sale.SalespersonId))
                sale.SalespersonId = IdGenerator.ExtractSalespersonId(sale.SalespersonRaw);
            else
                sale.SalespersonId = sale.SalespersonId.Trim().ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(sale.PartyId))
                sale.PartyId = IdGenerator.GeneratePartyId(sale.PartyName);
        }

        foreach (var ret in wb.Returns)
        {
            if (ret.NetSales > 0)
                ret.NetSales = -ret.NetSales;

            if (string.IsNullOrWhiteSpace(ret.SalespersonId))
                ret.SalespersonId = IdGenerator.ExtractSalespersonId(ret.SalespersonRaw);
            else
                ret.SalespersonId = ret.SalespersonId.Trim().ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(ret.PartyId))
                ret.PartyId = IdGenerator.GeneratePartyId(ret.PartyName);
        }

        foreach (var amd in wb.Amendments)
        {
            if (string.IsNullOrWhiteSpace(amd.PartyId))
                amd.PartyId = IdGenerator.GeneratePartyId(amd.PartyName);
        }
    }

    public async Task<PagedResult<Sale>> GetSalesAsync(SalesFilter filter, CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        var query = ApplySalesFilters(wb.Sales, filter);
        return Paginate(query, filter.Page, filter.PageSize);
    }

    public async Task<PagedResult<Sale>> GetSalesHistoryAsync(SalesFilter filter, CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        var query = ApplySalesFilters(wb.SalesHistory, filter);
        return Paginate(query, filter.Page, filter.PageSize);
    }

    public async Task<PagedResult<Return>> GetReturnsAsync(ReturnFilter filter, CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        var query = ApplyReturnFilters(wb.Returns, filter);
        return Paginate(query, filter.Page, filter.PageSize);
    }

    public async Task<PagedResult<Amendment>> GetAmendmentsAsync(AmendmentFilter filter, CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        var query = ApplyAmendmentFilters(wb.Amendments, filter, wb.Sales);
        return Paginate(query, filter.Page, filter.PageSize);
    }

    public async Task<Totals> GetSalesTotalsAsync(SalesFilter filter, CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        var filtered = ApplySalesFilters(wb.Sales, filter).ToList();
        return new Totals
        {
            BillCount = filtered.Count,
            NetSalesSum = filtered.Sum(s => s.NetSales)
        };
    }

    public async Task<Totals> GetSalesHistoryTotalsAsync(SalesFilter filter, CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        var filtered = ApplySalesFilters(wb.SalesHistory, filter).ToList();
        return new Totals
        {
            BillCount = filtered.Count,
            NetSalesSum = filtered.Sum(s => s.NetSales)
        };
    }

    public async Task<Totals> GetReturnsTotalsAsync(ReturnFilter filter, CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        var filtered = ApplyReturnFilters(wb.Returns, filter).ToList();
        return new Totals
        {
            BillCount = filtered.Count,
            NetSalesSum = filtered.Sum(r => r.NetSales)
        };
    }

    public async Task<Totals> GetAmendmentsTotalsAsync(AmendmentFilter filter, CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        var filtered = ApplyAmendmentFilters(wb.Amendments, filter, wb.Sales).ToList();
        return new Totals
        {
            BillCount = filtered.Count,
            NetSalesSum = filtered.Sum(a => a.NetSales)
        };
    }

    public async Task<PaymentTotals> GetPaymentTotalsAsync(SalesFilter filter, CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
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
    }

    public async Task<IReadOnlyList<SalespersonSummaryCard>> GetSalespersonSummariesAsync(SalesFilter filter, CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);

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

        // Group sales by SalespersonId
        var salesBySp = matchingSales
            .Where(s => !string.IsNullOrWhiteSpace(s.SalespersonId))
            .GroupBy(s => s.SalespersonId.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // Group returns by SalespersonId
        var returnsBySp = matchingReturns
            .Where(r => !string.IsNullOrWhiteSpace(r.SalespersonId))
            .GroupBy(r => r.SalespersonId.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // Collect all distinct IDs from the alias service and from the workbook
        var spMap = _aliasService.GetAllSalespeople()
            .Where(sp => !string.IsNullOrWhiteSpace(sp.Id))
            .ToDictionary(sp => sp.Id.Trim().ToUpperInvariant(), sp => sp, StringComparer.OrdinalIgnoreCase);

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

        return cards;
    }

    public async Task<IReadOnlyList<string>> GetDistinctPartiesAsync(CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        var parties = wb.Sales.Select(s => s.PartyName)
            .Concat(wb.SalesHistory.Select(s => s.PartyName))
            .Concat(wb.Returns.Select(r => r.PartyName))
            .Concat(wb.Amendments.Select(a => a.PartyName))
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p)
            .ToList();

        return parties;
    }

    public async Task<IReadOnlyList<Party>> GetDistinctPartyListAsync(CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        var parties = wb.Sales.Select(s => new Party { Id = s.PartyId, Name = s.PartyName })
            .Concat(wb.SalesHistory.Select(s => new Party { Id = s.PartyId, Name = s.PartyName }))
            .Concat(wb.Returns.Select(r => new Party { Id = r.PartyId, Name = r.PartyName }))
            .Concat(wb.Amendments.Select(a => new Party { Id = a.PartyId, Name = a.PartyName }))
            .Concat(_customParties)
            .Where(p => !string.IsNullOrWhiteSpace(p.Id))
            .GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(p => p.Name)
            .ToList();

        return parties;
    }

    public async Task<IReadOnlyList<Sale>> GetAllSalesForLookupAsync(CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        return wb.Sales.OrderByDescending(s => s.BillDate).Take(300).ToList();
    }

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

        wb.Sales.Insert(0, sale);
        await _cacheService.SaveAsync(wb, ct);
        return OperationResult.Ok($"Sale {sale.BillRefNo} added successfully.");
    }

    public async Task<OperationResult> UpdateSalePaymentStatusAsync(string billRefNo, PaymentStatus status, decimal paymentAmount, DateTime? paymentDate, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(billRefNo))
            return OperationResult.Fail("Bill Reference No is required.");

        var wb = await GetWorkbookAsync(ct);
        var matching = wb.Sales.FirstOrDefault(s => string.Equals(s.BillRefNo?.Trim(), billRefNo.Trim(), StringComparison.OrdinalIgnoreCase));
        if (matching == null)
            return OperationResult.Fail($"Bill {billRefNo} not found in sales register.");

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

        await _cacheService.SaveAsync(wb, ct);
        return OperationResult.Ok($"Payment status for bill {billRefNo} updated to {status}.");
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

        wb.Returns.Insert(0, ret);
        await _cacheService.SaveAsync(wb, ct);
        return OperationResult.Ok($"Return for bill {ret.BillRefNo} added successfully.");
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

        wb.Amendments.Insert(0, amendment);
        await _cacheService.SaveAsync(wb, ct);
        return OperationResult.Ok($"Amendment for bill {amendment.BillRefNo} added successfully.");
    }

    public async Task<OperationResult> AddPartyAsync(Party party, CancellationToken ct = default)
    {
        if (party == null || string.IsNullOrWhiteSpace(party.Name))
            return OperationResult.Fail("Party Name is required.");

        var partyId = string.IsNullOrWhiteSpace(party.Id) ? IdGenerator.GeneratePartyId(party.Name) : party.Id.Trim().ToUpperInvariant();
        var newParty = new Party { Id = partyId, Name = party.Name.Trim() };

        if (!_customParties.Any(p => string.Equals(p.Id, partyId, StringComparison.OrdinalIgnoreCase)))
        {
            _customParties.Add(newParty);
        }

        return OperationResult.Ok($"Party '{newParty.Name}' ({newParty.Id}) added successfully.");
    }

    public async Task<IReadOnlyList<string>> GetDistinctSalespeopleAsync(CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        var salespersonIds = wb.Sales.Select(s => s.SalespersonId)
            .Concat(wb.SalesHistory.Select(s => s.SalespersonId))
            .Concat(wb.Returns.Select(r => r.SalespersonId))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id)
            .ToList();

        return salespersonIds;
    }

    public async Task<IReadOnlyList<MonthOption>> GetAvailableMonthsAsync(string? salespersonId = null, CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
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

        return monthSet
            .OrderByDescending(m => m.Year)
            .ThenByDescending(m => m.Month)
            .Select(m => new MonthOption(m.Year, m.Month))
            .ToList();
    }

    public async Task<RefreshResult> RefreshAsync(CancellationToken ct = default)
    {
        try
        {
            using var stream = await _mailService.FetchLatestWorkbookAsync(ct);
            if (stream == null)
            {
                return new RefreshResult
                {
                    Success = false,
                    ErrorMessage = "Failed to fetch workbook from mailbox. Ensure new email with 'sales register' subject exists."
                };
            }

            var parsedWorkbook = await _parser.ParseAsync(stream, ct);
            var validation = _validator.Validate(parsedWorkbook, PaymentStatus.NotRecorded);

            if (!validation.IsValid)
            {
                Logger.Warning($"Downloaded workbook invalid: {validation.ErrorMessage}. Retaining last good copy.");
                return new RefreshResult
                {
                    Success = false,
                    ErrorMessage = $"Workbook validation failed: {validation.ErrorMessage}"
                };
            }

            EnsureIds(parsedWorkbook);
            await _cacheService.SaveAsync(parsedWorkbook, ct);
            _cachedWorkbook = parsedWorkbook;

            return new RefreshResult
            {
                Success = true,
                RefreshedAt = DateTime.UtcNow,
                SalesCount = parsedWorkbook.Sales.Count,
                HistoryCount = parsedWorkbook.SalesHistory.Count,
                ReturnsCount = parsedWorkbook.Returns.Count,
                AmendmentsCount = parsedWorkbook.Amendments.Count
            };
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
            var search = filter.SearchText.Trim();
            query = query.Where(s =>
                s.BillRefNo.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                s.PartyName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                s.SalespersonRaw.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                s.SalespersonId.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                s.GrnNumber.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                s.PoNumber.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                s.Remarks.Contains(search, StringComparison.OrdinalIgnoreCase));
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
            var search = filter.SearchText.Trim();
            query = query.Where(r =>
                r.BillRefNo.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                r.PartyName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                r.SalespersonRaw.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                r.SalespersonId.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                r.Reason.Contains(search, StringComparison.OrdinalIgnoreCase));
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
            var search = filter.SearchText.Trim();
            query = query.Where(a =>
                a.BillRefNo.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                a.PartyName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                a.AmendmentText.Contains(search, StringComparison.OrdinalIgnoreCase));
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
}
