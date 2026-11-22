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
            ResolveCanonicalNames(_cachedWorkbook);
            return _cachedWorkbook;
        }

        // Initial fetch if cache is empty
        var refreshResult = await RefreshAsync(ct);
        if (_cachedWorkbook != null)
            return _cachedWorkbook;

        return new Workbook { IsValid = false, ValidationError = refreshResult.ErrorMessage ?? "No data available" };
    }

    private void ResolveCanonicalNames(Workbook wb)
    {
        // Resolve canonical names for Sales
        for (int i = 0; i < wb.Sales.Count; i++)
        {
            var sale = wb.Sales[i];
            if (string.IsNullOrEmpty(sale.SalespersonCanonical))
            {
                var canonical = _aliasService.ResolveCanonicalName(sale.SalespersonRaw);
                sale.SalespersonCanonical = canonical;
                wb.Sales[i] = sale;
            }
        }

        // Resolve canonical names for SalesHistory
        for (int i = 0; i < wb.SalesHistory.Count; i++)
        {
            var history = wb.SalesHistory[i];
            if (string.IsNullOrEmpty(history.SalespersonCanonical))
            {
                var canonical = _aliasService.ResolveCanonicalName(history.SalespersonRaw);
                wb.SalesHistory[i] = new Sale
                {
                    Month = history.Month,
                    SalespersonRaw = history.SalespersonRaw,
                    SalespersonCanonical = canonical,
                    BillDate = history.BillDate,
                    BillRefNo = history.BillRefNo,
                    PartyName = history.PartyName,
                    NetSales = history.NetSales,
                    CrAdj = history.CrAdj,
                    DeliveryStatus = history.DeliveryStatus,
                    GrnRequired = history.GrnRequired,
                    GrnNumber = history.GrnNumber,
                    GrnDate = history.GrnDate,
                    GrnAmount = history.GrnAmount,
                    PoNumber = history.PoNumber,
                    PaymentDate = history.PaymentDate,
                    PaymentAmount = history.PaymentAmount,
                    Damage = history.Damage,
                    Remarks = history.Remarks,
                    IsDuplicateBillRef = history.IsDuplicateBillRef
                };
            }
        }

        // Resolve canonical names for Returns
        for (int i = 0; i < wb.Returns.Count; i++)
        {
            var ret = wb.Returns[i];
            if (string.IsNullOrEmpty(ret.SalespersonCanonical))
            {
                var canonical = _aliasService.ResolveCanonicalName(ret.SalespersonRaw);
                ret.SalespersonCanonical = canonical;
                wb.Returns[i] = ret;
            }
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
        var query = ApplyAmendmentFilters(wb.Amendments, filter);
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
        var filtered = ApplyAmendmentFilters(wb.Amendments, filter).ToList();
        return new Totals
        {
            BillCount = filtered.Count,
            NetSalesSum = filtered.Sum(a => a.NetSales)
        };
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

    public async Task<IReadOnlyList<string>> GetDistinctSalespeopleAsync(CancellationToken ct = default)
    {
        var wb = await GetWorkbookAsync(ct);
        var salespeople = wb.Sales.Select(s => s.SalespersonCanonical)
            .Concat(wb.SalesHistory.Select(s => s.SalespersonCanonical))
            .Concat(wb.Returns.Select(r => r.SalespersonCanonical))
            .Where(sp => !string.IsNullOrWhiteSpace(sp))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(sp => sp)
            .ToList();

        return salespeople;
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
            var validation = _validator.Validate(parsedWorkbook,PaymentStatus.NotRecorded);

            if (!validation.IsValid)
            {
                Logger.Warning($"Downloaded workbook invalid: {validation.ErrorMessage}. Retaining last good copy.");
                return new RefreshResult
                {
                    Success = false,
                    ErrorMessage = $"Workbook validation failed: {validation.ErrorMessage}"
                };
            }

            ResolveCanonicalNames(parsedWorkbook);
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

        if (!string.IsNullOrWhiteSpace(filter.SalespersonCanonical))
        {
            query = query.Where(s => string.Equals(s.SalespersonCanonical, filter.SalespersonCanonical, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            var search = filter.SearchText.Trim();
            query = query.Where(s =>
                s.BillRefNo.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                s.PartyName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                s.SalespersonRaw.Contains(search, StringComparison.OrdinalIgnoreCase) ||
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

        if (filter.DeliveryStatus.HasValue)
        {
            query = query.Where(s => s.DeliveryStatus == filter.DeliveryStatus.Value);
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

        if (!string.IsNullOrWhiteSpace(filter.SalespersonCanonical))
        {
            query = query.Where(r => string.Equals(r.SalespersonCanonical, filter.SalespersonCanonical, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            var search = filter.SearchText.Trim();
            query = query.Where(r =>
                r.BillRefNo.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                r.PartyName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                r.SalespersonRaw.Contains(search, StringComparison.OrdinalIgnoreCase) ||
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

    private IEnumerable<Amendment> ApplyAmendmentFilters(IEnumerable<Amendment> items, AmendmentFilter filter)
    {
        var query = items;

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