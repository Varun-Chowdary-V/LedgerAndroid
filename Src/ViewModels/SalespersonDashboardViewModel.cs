using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using System.Windows.Input;

namespace LedgerAndroid.Src.ViewModels;

public class SalespersonDashboardViewModel : BaseViewModel, IQueryAttributable
{
    /// <summary>Navigation parameter key used when an admin opens this page "as" a salesperson.</summary>
    public const string SalespersonQueryKey = "Salesperson";

    /// <summary>Pushed route (registered in AppShell) the admin uses to open this page as a salesperson.</summary>
    public const string ViewAsRoute = "ViewSalesperson";

    private readonly ISalesService _salesService;
    private readonly ISessionService _sessionService;
    private readonly IAliasService _aliasService;

    private Salesperson? _viewedSalesperson;   // set when an admin is viewing as a salesperson
    private string _salespersonName = string.Empty;
    private int _salesCount;
    private decimal _salesAmount;
    // Sales History option disabled - currently unused
    // private int _historyCount;
    // private decimal _historyAmount;
    private int _returnsCount;
    private decimal _returnsAmount;
    private int _amendmentsCount;
    private decimal _amendmentsAmount;
    private int _paidBillsCount;
    private decimal _paidBillsAmount;
    private int _unpaidBillsCount;
    private decimal _notReceivedBillsAmount;
    private bool _isCustomNoData;
    private bool _isInitialLoading = true;
    private string _customEmptyTitle = "No data";
    private string _customEmptySubtitle = "No matching records in the selected custom range.";

    public event Action? ScrollToTransactionsRequested;

    /// <summary>All time / Monthly / Financial year / Custom filter (bound to PeriodFilterView).</summary>
    public PeriodSelector Period { get; } = new();

    /// <summary>Transactions list at the bottom of the page (Sales / Paid / Not Recorded / Returns / Amendments).</summary>
    public TransactionsList Transactions { get; }

    private string? _salespersonId;   // salesperson ID whose data is being shown

    public string SalespersonName
    {
        get => _salespersonName;
        private set => SetProperty(ref _salespersonName, value);
    }

    public int SalesCount
    {
        get => _salesCount;
        set
        {
            SetProperty(ref _salesCount, value);
            OnPropertyChanged(nameof(SalesAmountDisplay));
            OnPropertyChanged(nameof(SalesCountDisplay));
        }
    }

    public decimal SalesAmount
    {
        get => _salesAmount;
        set
        {
            SetProperty(ref _salesAmount, value);
            OnPropertyChanged(nameof(NetSalesAmount));
            OnPropertyChanged(nameof(SalesAmountDisplay));
            OnPropertyChanged(nameof(SalesCountDisplay));
        }
    }

    /// <summary>Net Sales after deducting Returns (Returns are negative).</summary>
    public decimal NetSalesAmount => SalesAmount + ReturnsAmount;

    public string SalesAmountDisplay =>
        Period.IsCustomMode && SalesCount == 0 && ReturnsCount == 0
            ? "No data"
            : CurrencyFormatter.Format(NetSalesAmount);

    public string SalesCountDisplay =>
        Period.IsCustomMode && SalesCount == 0 && ReturnsCount == 0
            ? "No sales"
            : ReturnsAmount < 0
                ? $"Gross {CurrencyFormatter.Format(SalesAmount)} · Returns {CurrencyFormatter.Format(ReturnsAmount)} · {SalesCount:N0} bills"
                : $"Gross {CurrencyFormatter.Format(SalesAmount)} · {SalesCount:N0} bills";

    // Sales History option disabled - currently unused
    // public int HistoryCount
    // {
    //     get => _historyCount;
    //     set => SetProperty(ref _historyCount, value);
    // }
    //
    // public decimal HistoryAmount
    // {
    //     get => _historyAmount;
    //     set
    //     {
    //         SetProperty(ref _historyAmount, value);
    //         OnPropertyChanged(nameof(HistoryAmountDisplay));
    //     }
    // }
    //
    // public string HistoryAmountDisplay =>
    //     CurrencyFormatter.Format(HistoryAmount);

    public int ReturnsCount
    {
        get => _returnsCount;
        set
        {
            SetProperty(ref _returnsCount, value);
            OnPropertyChanged(nameof(ReturnsAmountDisplay));
            OnPropertyChanged(nameof(ReturnsCountDisplay));
            OnPropertyChanged(nameof(SalesAmountDisplay));
            OnPropertyChanged(nameof(SalesCountDisplay));
        }
    }

    public decimal ReturnsAmount
    {
        get => _returnsAmount;
        set
        {
            SetProperty(ref _returnsAmount, value);
            OnPropertyChanged(nameof(NetSalesAmount));
            OnPropertyChanged(nameof(ReturnsAmountDisplay));
            OnPropertyChanged(nameof(SalesAmountDisplay));
            OnPropertyChanged(nameof(SalesCountDisplay));
        }
    }

    public string ReturnsAmountDisplay =>
        Period.IsCustomMode && ReturnsCount == 0
            ? "No data"
            : CurrencyFormatter.Format(ReturnsAmount);

    public string ReturnsCountDisplay =>
        Period.IsCustomMode && ReturnsCount == 0
            ? "No returns"
            : $"{ReturnsCount:N0} return bills";

    public int AmendmentsCount
    {
        get => _amendmentsCount;
        set
        {
            SetProperty(ref _amendmentsCount, value);
            OnPropertyChanged(nameof(AmendmentsAmountDisplay));
            OnPropertyChanged(nameof(AmendmentsCountDisplay));
        }
    }

    public decimal AmendmentsAmount
    {
        get => _amendmentsAmount;
        set
        {
            SetProperty(ref _amendmentsAmount, value);
            OnPropertyChanged(nameof(AmendmentsAmountDisplay));
        }
    }

    public string AmendmentsAmountDisplay =>
        Period.IsCustomMode && AmendmentsCount == 0
            ? "No data"
            : CurrencyFormatter.Format(AmendmentsAmount);

    public string AmendmentsCountDisplay =>
        Period.IsCustomMode && AmendmentsCount == 0
            ? "No amendments"
            : $"{AmendmentsCount:N0} entries";

    public int PaidBillsCount
    {
        get => _paidBillsCount;
        set
        {
            SetProperty(ref _paidBillsCount, value);
            OnPropertyChanged(nameof(PaidBillsDisplay));
            OnPropertyChanged(nameof(PaidBillsCountDisplay));
        }
    }

    public decimal PaidBillsAmount
    {
        get => _paidBillsAmount;
        set
        {
            SetProperty(ref _paidBillsAmount, value);
            OnPropertyChanged(nameof(PaidBillsDisplay));
        }
    }

    public string PaidBillsDisplay =>
        Period.IsCustomMode && PaidBillsCount == 0
            ? "No data"
            : CurrencyFormatter.Format(PaidBillsAmount);

    public string PaidBillsCountDisplay =>
        Period.IsCustomMode && PaidBillsCount == 0
            ? "No paid bills"
            : $"{PaidBillsCount:N0} bills";

    public int UnpaidBillsCount
    {
        get => _unpaidBillsCount;
        set
        {
            SetProperty(ref _unpaidBillsCount, value);
            OnPropertyChanged(nameof(NotReceivedBillsDisplay));
            OnPropertyChanged(nameof(UnpaidBillsCountDisplay));
        }
    }

    public decimal NotReceivedBillsAmount
    {
        get => _notReceivedBillsAmount;
        set
        {
            SetProperty(ref _notReceivedBillsAmount, value);
            OnPropertyChanged(nameof(NotReceivedBillsDisplay));
        }
    }

    public string NotReceivedBillsDisplay =>
        Period.IsCustomMode && UnpaidBillsCount == 0
            ? "No data"
            : CurrencyFormatter.Format(NotReceivedBillsAmount);

    public string UnpaidBillsCountDisplay =>
        Period.IsCustomMode && UnpaidBillsCount == 0
            ? "No pending bills"
            : $"{UnpaidBillsCount:N0} bills";

    public bool IsCustomNoData
    {
        get => _isCustomNoData;
        private set
        {
            SetProperty(ref _isCustomNoData, value);
            OnPropertyChanged(nameof(HasSummaryData));
            OnPropertyChanged(nameof(ShowSummaryContent));
        }
    }

    public bool IsInitialLoading
    {
        get => _isInitialLoading;
        private set
        {
            if (SetProperty(ref _isInitialLoading, value))
                OnPropertyChanged(nameof(ShowSummaryContent));
        }
    }

    public bool HasSummaryData => !IsCustomNoData;

    public bool ShowSummaryContent => HasSummaryData && !IsInitialLoading;

    public string CustomEmptyTitle
    {
        get => _customEmptyTitle;
        private set => SetProperty(ref _customEmptyTitle, value);
    }

    public string CustomEmptySubtitle
    {
        get => _customEmptySubtitle;
        private set => SetProperty(ref _customEmptySubtitle, value);
    }

    /// <summary>True when an admin opened this page from the admin dashboard (shows the Back button).</summary>
    public bool CanGoBack => _viewedSalesperson is not null;

    public ICommand LoadDataCommand { get; }
    public ICommand GoBackCommand { get; }
    public ICommand OpenDataEntryCommand { get; }
    public ICommand FilterTransactionsCommand { get; }

    public SalespersonDashboardViewModel(
        ISalesService salesService,
        ISessionService sessionService,
        IAliasService aliasService)
    {
        _salesService = salesService;
        _sessionService = sessionService;
        _aliasService = aliasService;

        LoadDataCommand = new Command(async () => await LoadDataAsync());
        GoBackCommand = new Command(async () => await Shell.Current.GoToAsync(".."));
        OpenDataEntryCommand = new Command(async () => await Shell.Current.GoToAsync("DataEntryPage"));
        FilterTransactionsCommand = new Command<string>(async (key) => await FilterTransactionsAsync(key));
        Transactions = new TransactionsList(
            _salesService,
            () => Period.Range,
            () => _salespersonId,
            () => Period.IsCustomMode && !Period.HasCustomApplied);
        Period.Changed += () => _ = LoadDataAsync();
    }

    /// <summary>
    /// Called by Shell on navigation. An admin passes the chosen Salesperson; any navigation that
    /// doesn't (e.g. a salesperson logging in) clears it so the logged-in user's own data is shown.
    /// </summary>
    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _viewedSalesperson = query.TryGetValue(SalespersonQueryKey, out var value)
            ? value as Salesperson
            : null;
        OnPropertyChanged(nameof(CanGoBack));
        _ = LoadDataAsync();
    }

    public async Task LoadDataAsync()
    {
        IsBusy = true;
        ErrorMessage = null;

        try
        {
            // Who are we showing? Admin's "view as" selection wins; otherwise the logged-in salesperson.
            string? spId;
            if (_viewedSalesperson is not null)
            {
                spId = _viewedSalesperson.Id?.Trim().ToUpperInvariant();
                SalespersonName = _viewedSalesperson.DisplayWithId;
            }
            else
            {
                var user = await _sessionService.RestoreSessionAsync();
                spId = user?.LinkedSalespersonId?.Trim().ToUpperInvariant();
                var sp = !string.IsNullOrWhiteSpace(spId) ? _aliasService.GetSalespersonById(spId) : null;
                SalespersonName = sp?.DisplayWithId ?? spId ?? user?.Username ?? string.Empty;
            }

            // Never fall back to "everyone's data" if no salesperson is linked to this account.
            if (string.IsNullOrWhiteSpace(spId))
            {
                _salespersonId = null;
                ErrorMessage = "No salesperson ID is linked to this account.";
                return;
            }
            _salespersonId = spId;

            var availableMonths = await _salesService.GetAvailableMonthsAsync(spId);
            Period.SetAvailableMonths(availableMonths);

            if (Period.IsCustomMode && !Period.HasCustomApplied)
            {
                SalesCount = 0;
                SalesAmount = 0;
                ReturnsCount = 0;
                ReturnsAmount = 0;
                AmendmentsCount = 0;
                AmendmentsAmount = 0;
                PaidBillsCount = 0;
                PaidBillsAmount = 0;
                UnpaidBillsCount = 0;
                NotReceivedBillsAmount = 0;

                CustomEmptyTitle = "No data";
                CustomEmptySubtitle = "Pick From and To dates above, then tap Apply.";
                IsCustomNoData = true;
                RefreshSummaryDisplayProperties();
                await Transactions.ReloadAsync();
                return;
            }

            var (from, to) = Period.Range;
            var salesFilter = new SalesFilter
            {
                SalespersonId = spId,
                DateFrom = from,
                DateTo = to
            };
            var returnFilter = new ReturnFilter
            {
                SalespersonId = spId,
                DateFrom = from,
                DateTo = to
            };
            var amendmentFilter = new AmendmentFilter
            {
                SalespersonId = spId,
                DateFrom = from,
                DateTo = to
            };

            // Totals cover ALL matching rows
            var salesTotals = await _salesService.GetSalesTotalsAsync(salesFilter);
            // var historyTotals = await _salesService.GetSalesHistoryTotalsAsync(salesFilter); // Sales History disabled
            var returnTotals = await _salesService.GetReturnsTotalsAsync(returnFilter);
            var amendmentTotals = await _salesService.GetAmendmentsTotalsAsync(amendmentFilter);
            var paymentTotals = await _salesService.GetPaymentTotalsAsync(salesFilter);

            SalesCount = salesTotals.BillCount;
            SalesAmount = salesTotals.NetSalesSum;

            // HistoryCount = historyTotals.BillCount; // Sales History disabled
            // HistoryAmount = historyTotals.NetSalesSum; // Sales History disabled

            ReturnsCount = returnTotals.BillCount;
            ReturnsAmount = returnTotals.NetSalesSum;

            AmendmentsCount = amendmentTotals.BillCount;
            AmendmentsAmount = amendmentTotals.NetSalesSum;

            PaidBillsCount = paymentTotals.PaidCount;
            PaidBillsAmount = paymentTotals.PaidAmount;
            UnpaidBillsCount = paymentTotals.NotReceivedCount;
            NotReceivedBillsAmount = paymentTotals.NotReceivedAmount;

            if (Period.IsCustomMode && SalesCount == 0 && ReturnsCount == 0 && AmendmentsCount == 0)
            {
                CustomEmptyTitle = "No data";
                CustomEmptySubtitle = "No sales, returns, or amendments found in the selected custom date range.";
                IsCustomNoData = true;
            }
            else
            {
                IsCustomNoData = false;
            }

            RefreshSummaryDisplayProperties();
            await Transactions.ReloadAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to load dashboard: {ex.Message}";
            Logger.Error("Salesperson dashboard error", ex);
        }
        finally
        {
            IsInitialLoading = false;
            IsBusy = false;
        }
    }

    private void RefreshSummaryDisplayProperties()
    {
        OnPropertyChanged(nameof(NetSalesAmount));
        OnPropertyChanged(nameof(SalesAmountDisplay));
        OnPropertyChanged(nameof(SalesCountDisplay));
        OnPropertyChanged(nameof(ReturnsAmountDisplay));
        OnPropertyChanged(nameof(ReturnsCountDisplay));
        OnPropertyChanged(nameof(AmendmentsAmountDisplay));
        OnPropertyChanged(nameof(AmendmentsCountDisplay));
        OnPropertyChanged(nameof(PaidBillsDisplay));
        OnPropertyChanged(nameof(PaidBillsCountDisplay));
        OnPropertyChanged(nameof(NotReceivedBillsDisplay));
        OnPropertyChanged(nameof(UnpaidBillsCountDisplay));
    }

    private async Task FilterTransactionsAsync(string? filterKey)
    {
        var type = filterKey switch
        {
            "Paid" => TransactionType.Paid,
            "NotRecorded" => TransactionType.NotRecorded,
            "Returns" => TransactionType.Returns,
            "Amendments" => TransactionType.Amendments,
            _ => TransactionType.Sales
        };

        await Transactions.SelectTypeAsync(type);
        ScrollToTransactionsRequested?.Invoke();
    }
}
