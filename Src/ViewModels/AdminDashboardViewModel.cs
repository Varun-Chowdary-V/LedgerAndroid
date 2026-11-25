using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using System.Collections.ObjectModel;
using System.Windows.Input;

namespace LedgerAndroid.Src.ViewModels;

public class AdminDashboardViewModel : BaseViewModel
{
    private readonly ISalesService _salesService;
    private readonly IAliasService _aliasService;
    private Salesperson? _selectedSalesperson;
    private DateTime? _lastUpdated;
    private int _totalSalesCount;
    // private int _totalHistoryCount; // Sales History option disabled - currently unused
    private int _totalReturnsCount;
    private decimal _totalReturnsAmount;
    private int _totalAmendmentsCount;
    private decimal _totalAmendmentsAmount;
    private decimal _totalSalesAmount;
    private int _paidBillsCount;
    private decimal _paidBillsAmount;
    private int _notReceivedBillsCount;
    private decimal _notReceivedBillsAmount;
    private bool _isCustomNoData;
    private bool _isInitialLoading = true;
    private string _customEmptyTitle = "No data";
    private string _customEmptySubtitle = "No matching records in the selected custom range.";
    private double _salespersonCardWidth = 265;

    public event Action? ScrollToTransactionsRequested;
    public event Action? SalespersonCardsReloaded;

    public ObservableCollection<Salesperson> Salespeople { get; } = new();

    /// <summary>Summary cards grouped by individual Salesperson ID.</summary>
    public ObservableCollection<SalespersonSummaryCard> SalespersonCards { get; } = new();

    /// <summary>All time / Monthly / Financial year / Custom filter (bound to PeriodFilterView).</summary>
    public PeriodSelector Period { get; } = new();

    /// <summary>Transactions list at the bottom of the page (Sales / Paid / Not Recorded / Returns / Amendments).</summary>
    public TransactionsList Transactions { get; }

    public Salesperson? SelectedSalesperson
    {
        get => _selectedSalesperson;
        set => SetProperty(ref _selectedSalesperson, value);
    }

    public DateTime? LastUpdated
    {
        get => _lastUpdated;
        set => SetProperty(ref _lastUpdated, value);
    }

    public int TotalSalesCount
    {
        get => _totalSalesCount;
        set
        {
            SetProperty(ref _totalSalesCount, value);
            OnPropertyChanged(nameof(TotalSalesDisplay));
            OnPropertyChanged(nameof(TotalSalesCountDisplay));
        }
    }

    // Sales History option disabled - currently unused
    // public int TotalHistoryCount
    // {
    //     get => _totalHistoryCount;
    //     set => SetProperty(ref _totalHistoryCount, value);
    // }

    public int TotalReturnsCount
    {
        get => _totalReturnsCount;
        set
        {
            SetProperty(ref _totalReturnsCount, value);
            OnPropertyChanged(nameof(TotalReturnsDisplay));
            OnPropertyChanged(nameof(TotalReturnsCountDisplay));
            OnPropertyChanged(nameof(TotalSalesDisplay));
            OnPropertyChanged(nameof(TotalSalesCountDisplay));
        }
    }

    public decimal TotalReturnsAmount
    {
        get => _totalReturnsAmount;
        set
        {
            SetProperty(ref _totalReturnsAmount, value);
            OnPropertyChanged(nameof(NetSalesAmount));
            OnPropertyChanged(nameof(TotalSalesDisplay));
            OnPropertyChanged(nameof(TotalSalesCountDisplay));
            OnPropertyChanged(nameof(TotalReturnsDisplay));
        }
    }

    public int TotalAmendmentsCount
    {
        get => _totalAmendmentsCount;
        set
        {
            SetProperty(ref _totalAmendmentsCount, value);
            OnPropertyChanged(nameof(TotalAmendmentsDisplay));
            OnPropertyChanged(nameof(TotalAmendmentsCountDisplay));
        }
    }

    public decimal TotalAmendmentsAmount
    {
        get => _totalAmendmentsAmount;
        set
        {
            SetProperty(ref _totalAmendmentsAmount, value);
            OnPropertyChanged(nameof(TotalAmendmentsDisplay));
        }
    }

    public decimal TotalSalesAmount
    {
        get => _totalSalesAmount;
        set
        {
            SetProperty(ref _totalSalesAmount, value);
            OnPropertyChanged(nameof(NetSalesAmount));
            OnPropertyChanged(nameof(TotalSalesDisplay));
            OnPropertyChanged(nameof(TotalSalesCountDisplay));
        }
    }

    /// <summary>Net Sales after deducting Returns (Returns are negative).</summary>
    public decimal NetSalesAmount => TotalSalesAmount + TotalReturnsAmount;

    public string TotalSalesDisplay =>
        Period.IsCustomMode && TotalSalesCount == 0 && TotalReturnsCount == 0
            ? "No data"
            : CurrencyFormatter.Format(NetSalesAmount);

    public string TotalSalesCountDisplay =>
        Period.IsCustomMode && TotalSalesCount == 0 && TotalReturnsCount == 0
            ? "No sales in selected range"
            : TotalReturnsAmount < 0
                ? $"Gross {CurrencyFormatter.Format(TotalSalesAmount)} · Returns {CurrencyFormatter.Format(TotalReturnsAmount)} · {TotalSalesCount:N0} bills"
                : $"Gross {CurrencyFormatter.Format(TotalSalesAmount)} · {TotalSalesCount:N0} bills recorded";

    public string TotalReturnsDisplay =>
        Period.IsCustomMode && TotalReturnsCount == 0
            ? "No data"
            : CurrencyFormatter.Format(TotalReturnsAmount);

    public string TotalReturnsCountDisplay =>
        Period.IsCustomMode && TotalReturnsCount == 0
            ? "No returns"
            : $"{TotalReturnsCount:N0} return bills";

    public string TotalAmendmentsDisplay =>
        Period.IsCustomMode && TotalAmendmentsCount == 0
            ? "No data"
            : CurrencyFormatter.Format(TotalAmendmentsAmount);

    public string TotalAmendmentsCountDisplay =>
        Period.IsCustomMode && TotalAmendmentsCount == 0
            ? "No amendments"
            : $"{TotalAmendmentsCount:N0} entries";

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

    public int NotReceivedBillsCount
    {
        get => _notReceivedBillsCount;
        set
        {
            SetProperty(ref _notReceivedBillsCount, value);
            OnPropertyChanged(nameof(NotReceivedBillsDisplay));
            OnPropertyChanged(nameof(NotReceivedBillsCountDisplay));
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
        Period.IsCustomMode && NotReceivedBillsCount == 0
            ? "No data"
            : CurrencyFormatter.Format(NotReceivedBillsAmount);

    public string NotReceivedBillsCountDisplay =>
        Period.IsCustomMode && NotReceivedBillsCount == 0
            ? "No pending bills"
            : $"{NotReceivedBillsCount:N0} bills";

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

    public double SalespersonCardWidth
    {
        get => _salespersonCardWidth;
        set => SetProperty(ref _salespersonCardWidth, value);
    }

    public ICommand LoadDataCommand { get; }
    public ICommand ManualRefreshCommand { get; }
    public ICommand ViewAsSalespersonCommand { get; }
    public ICommand OpenSalespersonCardCommand { get; }
    public ICommand OpenDataEntryCommand { get; }
    public ICommand FilterTransactionsCommand { get; }

    public AdminDashboardViewModel(ISalesService salesService, IAliasService aliasService)
    {
        _salesService = salesService;
        _aliasService = aliasService;

        LoadDataCommand = new Command(async () => await LoadDataAsync());
        ManualRefreshCommand = new Command(async () => await RefreshDataAsync());
        ViewAsSalespersonCommand = new Command(async () => await ViewAsSalespersonAsync(SelectedSalesperson));
        OpenSalespersonCardCommand = new Command<SalespersonSummaryCard>(async (card) => await OpenSalespersonCardAsync(card));
        OpenDataEntryCommand = new Command(async () => await Shell.Current.GoToAsync("DataEntryPage"));
        FilterTransactionsCommand = new Command<string>(async (key) => await FilterTransactionsAsync(key));

        Transactions = new TransactionsList(
            _salesService,
            () => Period.Range,
            () => null,
            () => Period.IsCustomMode && !Period.HasCustomApplied); // null = all salespeople
        Period.Changed += () => _ = LoadDataAsync();

        LoadSalespeople();
    }

    private void LoadSalespeople()
    {
        Salespeople.Clear();
        foreach (var sp in _aliasService.GetAllSalespeople())
        {
            Salespeople.Add(sp);
        }
    }

    // ---- Filter builders: apply the selected period to every filter type ----
    private SalesFilter BuildSalesFilter()
    {
        var (from, to) = Period.Range;
        return new SalesFilter { DateFrom = from, DateTo = to };
    }

    private ReturnFilter BuildReturnFilter()
    {
        var (from, to) = Period.Range;
        return new ReturnFilter { DateFrom = from, DateTo = to };
    }

    private AmendmentFilter BuildAmendmentFilter()
    {
        var (from, to) = Period.Range;
        return new AmendmentFilter { DateFrom = from, DateTo = to };
    }

    public async Task LoadDataAsync()
    {
        IsBusy = true;
        ErrorMessage = null;

        try
        {
            var availableMonths = await _salesService.GetAvailableMonthsAsync();
            Period.SetAvailableMonths(availableMonths);

            if (Period.IsCustomMode && !Period.HasCustomApplied)
            {
                TotalSalesCount = 0;
                TotalSalesAmount = 0;
                TotalReturnsCount = 0;
                TotalReturnsAmount = 0;
                TotalAmendmentsCount = 0;
                TotalAmendmentsAmount = 0;
                PaidBillsCount = 0;
                PaidBillsAmount = 0;
                NotReceivedBillsCount = 0;
                NotReceivedBillsAmount = 0;
                SalespersonCards.Clear();

                CustomEmptyTitle = "No data";
                CustomEmptySubtitle = "Pick From and To dates above, then tap Apply.";
                IsCustomNoData = true;
                RefreshSummaryDisplayProperties();
                await Transactions.ReloadAsync();
            SalespersonCardsReloaded?.Invoke();
                return;
            }

            var salesFilter = BuildSalesFilter();
            var salesTotals = await _salesService.GetSalesTotalsAsync(salesFilter);
            // var historyTotals = await _salesService.GetSalesHistoryTotalsAsync(salesFilter); // Sales History disabled
            var returnTotals = await _salesService.GetReturnsTotalsAsync(BuildReturnFilter());
            var amendmentTotals = await _salesService.GetAmendmentsTotalsAsync(BuildAmendmentFilter());
            var paymentTotals = await _salesService.GetPaymentTotalsAsync(salesFilter);

            TotalSalesCount = salesTotals.BillCount;
            TotalSalesAmount = salesTotals.NetSalesSum;
            // TotalHistoryCount = historyTotals.BillCount; // Sales History disabled
            TotalReturnsCount = returnTotals.BillCount;
            TotalReturnsAmount = returnTotals.NetSalesSum;
            TotalAmendmentsCount = amendmentTotals.BillCount;
            TotalAmendmentsAmount = amendmentTotals.NetSalesSum;

            PaidBillsCount = paymentTotals.PaidCount;
            PaidBillsAmount = paymentTotals.PaidAmount;
            NotReceivedBillsCount = paymentTotals.NotReceivedCount;
            NotReceivedBillsAmount = paymentTotals.NotReceivedAmount;

            var summaries = await _salesService.GetSalespersonSummariesAsync(salesFilter);
            SalespersonCards.Clear();
            foreach (var card in summaries)
            {
                if (Period.IsCustomMode && card.BillCount == 0 && card.ReturnsCount == 0)
                    continue;

                SalespersonCards.Add(card);
            }

            if (Period.IsCustomMode && TotalSalesCount == 0 && TotalReturnsCount == 0 && TotalAmendmentsCount == 0)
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

            // Sync picker items with all discovered salespeople if any are missing
            var existingIds = new HashSet<string>(Salespeople.Select(s => s.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var card in summaries)
            {
                if (!string.IsNullOrWhiteSpace(card.Id) && !existingIds.Contains(card.Id))
                {
                    Salespeople.Add(new Salesperson
                    {
                        Id = card.Id,
                        DisplayName = card.DisplayName
                    });
                    existingIds.Add(card.Id);
                }
            }

            await Transactions.ReloadAsync();
            SalespersonCardsReloaded?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to load admin summary: {ex.Message}";
            Logger.Error("Admin summary error", ex);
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
        OnPropertyChanged(nameof(TotalSalesDisplay));
        OnPropertyChanged(nameof(TotalSalesCountDisplay));
        OnPropertyChanged(nameof(TotalReturnsDisplay));
        OnPropertyChanged(nameof(TotalReturnsCountDisplay));
        OnPropertyChanged(nameof(TotalAmendmentsDisplay));
        OnPropertyChanged(nameof(TotalAmendmentsCountDisplay));
        OnPropertyChanged(nameof(PaidBillsDisplay));
        OnPropertyChanged(nameof(PaidBillsCountDisplay));
        OnPropertyChanged(nameof(NotReceivedBillsDisplay));
        OnPropertyChanged(nameof(NotReceivedBillsCountDisplay));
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

    public async Task RefreshDataAsync()
    {
        IsBusy = true;
        ErrorMessage = null;

        try
        {
            var result = await _salesService.RefreshAsync();
            if (result.Success)
            {
                LastUpdated = result.RefreshedAt;
                await LoadDataAsync();
            }
            else
            {
                ErrorMessage = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Refresh failed: {ex.Message}";
            Logger.Error("Refresh error", ex);
        }
        finally
        {
            IsInitialLoading = false;
            IsBusy = false;
        }
    }

    private async Task OpenSalespersonCardAsync(SalespersonSummaryCard? card)
    {
        if (card == null || string.IsNullOrWhiteSpace(card.Id))
            return;

        var sp = _aliasService.GetSalespersonById(card.Id) ?? new Salesperson
        {
            Id = card.Id,
            DisplayName = card.DisplayName
        };

        await ViewAsSalespersonAsync(sp);
    }

    private async Task ViewAsSalespersonAsync(Salesperson? salesperson)
    {
        if (salesperson is null)
        {
            ErrorMessage = "Please select a salesperson ID first";
            Logger.Info("No salesperson selected");
            return;
        }

        ErrorMessage = null;

        try
        {
            // Pushed navigation with chosen Salesperson
            await Shell.Current.GoToAsync(SalespersonDashboardViewModel.ViewAsRoute, new Dictionary<string, object>
            {
                [SalespersonDashboardViewModel.SalespersonQueryKey] = salesperson
            });
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to open salesperson dashboard: {ex.Message}";
            Logger.Error("View-as salesperson error", ex);
        }
    }
}
