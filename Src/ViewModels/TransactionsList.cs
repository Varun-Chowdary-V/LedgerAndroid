using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.ViewModels;

public enum TransactionType
{
    Sales,
    Paid,
    NotRecorded,
    Returns,
    Amendments
}

/// <summary>One display row in the transactions list (sale, return or amendment), holding the full record for expanded detail view.</summary>
public sealed record TransactionRow(
    string Title,
    string Subtitle,
    string Detail,
    string AmountDisplay,
    Sale? SaleItem = null,
    Return? ReturnItem = null,
    Amendment? AmendmentItem = null,
    bool IsNegative = false)
{
    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);
}

/// <summary>
/// Transactions list shown at the bottom of the dashboards, filtered by type
/// (Sales / Paid / Not Recorded / Returns / Amendments), by the dashboard's period and (optionally) by salesperson ID.
/// Bind to <c>TransactionsView</c>. Call <see cref="ReloadAsync"/> whenever the period/salesperson changes.
/// </summary>
public sealed class TransactionsList : INotifyPropertyChanged
{
    private const int PageSize = 10;

    private readonly ISalesService _salesService;
    private readonly Func<(DateTime? From, DateTime? To)> _range;
    private readonly Func<string?> _salespersonId;
    private readonly Func<bool>? _isUnappliedCustomProvider;

    private TransactionType _type = TransactionType.Sales;
    private int _page = 1;
    private int _totalCount;
    private int _version;                       // guards against out-of-order async results
    private bool _isLoading;
    private bool _hasMore;
    private string _summary = string.Empty;
    private string? _error;
    private string _searchText = string.Empty;
    private CancellationTokenSource? _searchDebounceCts;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableRangeCollection<TransactionRow> Items { get; } = new();

    public ICommand SelectSalesCommand { get; }
    public ICommand SelectPaidCommand { get; }
    public ICommand SelectNotRecordedCommand { get; }
    public ICommand SelectReturnsCommand { get; }
    public ICommand SelectAmendmentsCommand { get; }
    public ICommand LoadMoreCommand { get; }
    public ICommand OpenDetailCommand { get; }
    public ICommand ClearSearchCommand { get; }

    /// <param name="salespersonIdProvider">SalespersonId to restrict to, or null for everyone (admin).</param>
    /// <param name="isUnappliedCustomProvider">Optional check returning true when Custom mode is active but Apply has not yet been pressed.</param>
    public TransactionsList(
        ISalesService salesService,
        Func<(DateTime? From, DateTime? To)> rangeProvider,
        Func<string?> salespersonIdProvider,
        Func<bool>? isUnappliedCustomProvider = null)
    {
        _salesService = salesService;
        _range = rangeProvider;
        _salespersonId = salespersonIdProvider;
        _isUnappliedCustomProvider = isUnappliedCustomProvider;

        SelectSalesCommand = new Command(async () => await SelectTypeAsync(TransactionType.Sales));
        SelectPaidCommand = new Command(async () => await SelectTypeAsync(TransactionType.Paid));
        SelectNotRecordedCommand = new Command(async () => await SelectTypeAsync(TransactionType.NotRecorded));
        SelectReturnsCommand = new Command(async () => await SelectTypeAsync(TransactionType.Returns));
        SelectAmendmentsCommand = new Command(async () => await SelectTypeAsync(TransactionType.Amendments));
        LoadMoreCommand = new Command(async () => await LoadMoreAsync());
        OpenDetailCommand = new Command<TransactionRow>(async row => await OpenDetailAsync(row));
        ClearSearchCommand = new Command(() => SearchText = string.Empty);
    }

    public bool IsSalesSelected => _type == TransactionType.Sales;
    public bool IsPaidSelected => _type == TransactionType.Paid;
    public bool IsNotRecordedSelected => _type == TransactionType.NotRecorded;
    public bool IsReturnsSelected => _type == TransactionType.Returns;
    public bool IsAmendmentsSelected => _type == TransactionType.Amendments;

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            _isLoading = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLoadingInitialPage));
            OnPropertyChanged(nameof(IsLoadingMore));
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    public bool IsLoadingInitialPage => _isLoading && _page == 1;
    public bool IsLoadingMore => _isLoading && _page > 1;

    public bool HasMore
    {
        get => _hasMore;
        private set { _hasMore = value; OnPropertyChanged(); }
    }

    public string LoadMoreText
    {
        get
        {
            var remaining = _totalCount - Items.Count;
            if (remaining <= 0)
                return "Load More";

            return $"Load Next {Math.Min(PageSize, remaining)} ({Items.Count:N0} of {_totalCount:N0})";
        }
    }

    public string Summary
    {
        get => _summary;
        private set { _summary = value; OnPropertyChanged(); }
    }

    public string? Error
    {
        get => _error;
        private set { _error = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasError)); }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            var next = value ?? string.Empty;
            if (_searchText == next)
                return;

            _searchText = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSearchText));
            OnPropertyChanged(nameof(ShowSearchHint));
            OnPropertyChanged(nameof(EmptyText));
            ScheduleSearchReload();
        }
    }

    public bool HasSearchText => !string.IsNullOrWhiteSpace(_searchText);
    public bool ShowSearchHint => !HasSearchText && _isUnappliedCustomProvider?.Invoke() != true;
    public string SearchHintText => "Showing 10 records per page by default. Search above by bill no, party, ID, or salesperson to filter all transactions.";
    public string EmptyText => HasSearchText ? "No matching transactions found." : "No data";

    public bool HasError => !string.IsNullOrEmpty(_error);

    public bool IsEmpty => !_isLoading && Items.Count == 0 && !HasError;

    private async void ScheduleSearchReload()
    {
        _searchDebounceCts?.Cancel();
        _searchDebounceCts?.Dispose();
        var cts = new CancellationTokenSource();
        _searchDebounceCts = cts;

        try
        {
            if (HasSearchText)
                await Task.Delay(250, cts.Token);

            if (!cts.IsCancellationRequested)
                await ReloadAsync();
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke
        }
    }

    public async Task SelectTypeAsync(TransactionType type)
    {
        if (_type == type)
            return;

        _type = type;
        OnPropertyChanged(nameof(IsSalesSelected));
        OnPropertyChanged(nameof(IsPaidSelected));
        OnPropertyChanged(nameof(IsNotRecordedSelected));
        OnPropertyChanged(nameof(IsReturnsSelected));
        OnPropertyChanged(nameof(IsAmendmentsSelected));
        await ReloadAsync();
    }

    /// <summary>Clears the list and loads the first page for the current type / period / salesperson.</summary>
    public async Task ReloadAsync()
    {
        _version++;
        _page = 1;
        _totalCount = 0;
        Items.Clear();
        HasMore = false;
        OnPropertyChanged(nameof(LoadMoreText));
        OnPropertyChanged(nameof(ShowSearchHint));

        if (_isUnappliedCustomProvider?.Invoke() == true)
        {
            Summary = "No data";
            OnPropertyChanged(nameof(IsEmpty));
            return;
        }

        await LoadPageAsync();
    }

    public void ApplyPreloadedFirstPage(PagedResult<SaleOrReturnItem> page, Totals combinedTotals)
    {
        _version++;
        _page = 1;
        IsLoading = false;
        Error = null;
        bool showSalesperson = string.IsNullOrWhiteSpace(_salespersonId());
        var rows = new List<TransactionRow>(page.Items.Count);
        foreach (var item in page.Items)
        {
            rows.Add(item.SaleItem != null
                ? ToRow(item.SaleItem, showSalesperson)
                : ToRow(item.ReturnItem!, showSalesperson));
        }
        Items.ReplaceRange(rows);

        _totalCount = page.TotalCount;
        HasMore = page.HasNextPage;
        OnPropertyChanged(nameof(LoadMoreText));
        OnPropertyChanged(nameof(ShowSearchHint));
        Summary = page.TotalCount == 0
            ? "No data"
            : $"{page.TotalCount:N0} record{(page.TotalCount == 1 ? "" : "s")} (Sales + Returns) · Net {CurrencyFormatter.Format(combinedTotals.NetSalesSum)}";
        OnPropertyChanged(nameof(IsEmpty));
    }

    private async Task LoadMoreAsync()
    {
        if (_isLoading || !HasMore) return;
        _page++;
        await LoadPageAsync();
    }

    private async Task OpenDetailAsync(TransactionRow? row)
    {
        if (row is null)
            return;

        try
        {
            await Shell.Current.GoToAsync(TransactionDetailViewModel.Route, new Dictionary<string, object>
            {
                [TransactionDetailViewModel.RowQueryKey] = row
            });
        }
        catch (Exception ex)
        {
            Error = $"Failed to open transaction details: {ex.Message}";
            Logger.Error("Transaction detail navigation error", ex);
        }
    }

    private async Task LoadPageAsync()
    {
        var version = _version;
        IsLoading = true;
        Error = null;

        try
        {
            var (from, to) = _range();
            var spId = _salespersonId();
            var searchText = string.IsNullOrWhiteSpace(_searchText) ? null : _searchText.Trim();
            bool showSalesperson = string.IsNullOrWhiteSpace(spId);

            List<TransactionRow> rows;
            int total;
            bool hasNext;
            decimal? sum = null;   // only computed for page 1

            switch (_type)
            {
                case TransactionType.Sales:
                {
                    var filter = new SalesFilter
                    {
                        SalespersonId = spId, DateFrom = from, DateTo = to,
                        SearchText = searchText,
                        Page = _page, PageSize = PageSize
                    };
                    var result = await _salesService.GetSalesAndReturnsAsync(filter);
                    rows = result.Items
                        .Select(item => item.SaleItem != null
                            ? ToRow(item.SaleItem, showSalesperson)
                            : ToRow(item.ReturnItem!, showSalesperson))
                        .ToList();
                    total = result.TotalCount;
                    hasNext = result.HasNextPage;
                    if (_page == 1) sum = (await _salesService.GetSalesAndReturnsTotalsAsync(filter)).NetSalesSum;
                    break;
                }
                case TransactionType.Paid:
                {
                    var filter = new SalesFilter
                    {
                        SalespersonId = spId, DateFrom = from, DateTo = to,
                        SearchText = searchText,
                        PaymentStatus = PaymentStatus.Paid,
                        Page = _page, PageSize = PageSize
                    };
                    var result = await _salesService.GetSalesAsync(filter);
                    rows = result.Items.Select(s => ToRow(s, showSalesperson)).ToList();
                    total = result.TotalCount;
                    hasNext = result.HasNextPage;
                    if (_page == 1) sum = (await _salesService.GetSalesTotalsAsync(filter)).NetSalesSum;
                    break;
                }
                case TransactionType.NotRecorded:
                {
                    var filter = new SalesFilter
                    {
                        SalespersonId = spId, DateFrom = from, DateTo = to,
                        SearchText = searchText,
                        PaymentStatus = PaymentStatus.NotRecorded,
                        Page = _page, PageSize = PageSize
                    };
                    var result = await _salesService.GetSalesAsync(filter);
                    rows = result.Items.Select(s => ToRow(s, showSalesperson)).ToList();
                    total = result.TotalCount;
                    hasNext = result.HasNextPage;
                    if (_page == 1) sum = (await _salesService.GetSalesTotalsAsync(filter)).NetSalesSum;
                    break;
                }
                case TransactionType.Returns:
                {
                    var filter = new ReturnFilter
                    {
                        SalespersonId = spId, DateFrom = from, DateTo = to,
                        SearchText = searchText,
                        Page = _page, PageSize = PageSize
                    };
                    var result = await _salesService.GetReturnsAsync(filter);
                    rows = result.Items.Select(r => ToRow(r, showSalesperson)).ToList();
                    total = result.TotalCount;
                    hasNext = result.HasNextPage;
                    if (_page == 1) sum = (await _salesService.GetReturnsTotalsAsync(filter)).NetSalesSum;
                    break;
                }
                default:
                {
                    var filter = new AmendmentFilter
                    {
                        SalespersonId = spId,
                        SearchText = searchText,
                        DateFrom = from,
                        DateTo = to,
                        Page = _page,
                        PageSize = PageSize
                    };
                    var result = await _salesService.GetAmendmentsAsync(filter);
                    rows = result.Items.Select(ToRow).ToList();
                    total = result.TotalCount;
                    hasNext = result.HasNextPage;
                    if (_page == 1) sum = (await _salesService.GetAmendmentsTotalsAsync(filter)).NetSalesSum;
                    break;
                }
            }

            if (version != _version) return;   // a newer reload started; drop these results

            Items.AddRange(rows);

            _totalCount = total;
            HasMore = hasNext;
            OnPropertyChanged(nameof(LoadMoreText));
        OnPropertyChanged(nameof(ShowSearchHint));
            if (sum.HasValue)
            {
                Summary = total == 0
                    ? "No data"
                    : _type == TransactionType.Sales
                        ? $"{total:N0} record{(total == 1 ? "" : "s")} (Sales + Returns) · Net {CurrencyFormatter.Format(sum.Value)}"
                        : $"{total:N0} record{(total == 1 ? "" : "s")} · Total {CurrencyFormatter.Format(sum.Value)}";
            }
        }
        catch (Exception ex)
        {
            if (version != _version) return;
            Error = $"Failed to load transactions: {ex.Message}";
            Logger.Error("Transactions load error", ex);
        }
        finally
        {
            if (version == _version)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    // ---- Row builders ----

    private static string Money(decimal value) => CurrencyFormatter.Format(value);

    private static string FormatParty(string partyId, string partyName)
    {
        var clean = string.IsNullOrWhiteSpace(partyName) ? "(no party name)" : partyName;
        return !string.IsNullOrWhiteSpace(partyId) ? $"{partyId} · {clean}" : clean;
    }

    private static TransactionRow ToRow(Sale s, bool showSalesperson)
    {
        var detail = $"{s.DeliveryStatus.ToDisplayString()} · {s.PaymentStatusSummary}";
        if (showSalesperson && !string.IsNullOrWhiteSpace(s.SalespersonId))
            detail += $" · ID: {s.SalespersonId}";

        return new TransactionRow(
            FormatParty(s.PartyId, s.PartyName),
            $"Bill {s.BillRefNo} · {s.BillDate:dd MMM yyyy}",
            detail,
            Money(s.NetSales),
            SaleItem: s,
            IsNegative: s.NetSales < 0);
    }

    private static TransactionRow ToRow(Return r, bool showSalesperson)
    {
        var detail = string.IsNullOrWhiteSpace(r.Reason) ? "Return" : $"Return · {r.Reason}";
        if (showSalesperson && !string.IsNullOrWhiteSpace(r.SalespersonId))
            detail = $"{detail} · ID: {r.SalespersonId}";

        var negativeAmount = -Math.Abs(r.NetSales);
        return new TransactionRow(
            FormatParty(r.PartyId, r.PartyName),
            $"Bill {r.BillRefNo} · {r.BillDate:dd MMM yyyy}",
            detail,
            Money(negativeAmount),
            ReturnItem: r,
            IsNegative: true);
    }

    private static TransactionRow ToRow(Amendment a) =>
        new(FormatParty(a.PartyId, a.PartyName),
            $"Bill {a.BillRefNo} · {a.BillDate:dd MMM yyyy}",
            a.AmendmentText,
            Money(a.NetSales),
            AmendmentItem: a,
            IsNegative: a.NetSales < 0);

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
