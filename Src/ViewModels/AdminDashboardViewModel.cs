using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;

namespace LedgerAndroid.Src.ViewModels;

public class AdminDashboardViewModel : BaseViewModel
{
    private static readonly CultureInfo IndiaCulture = new("en-IN");

    private readonly ISalesService _salesService;
    private readonly IAliasService _aliasService;
    private Salesperson? _selectedSalesperson;
    private DateTime? _lastUpdated;
    private int _totalSalesCount;
    private int _totalHistoryCount;
    private int _totalReturnsCount;
    private int _totalAmendmentsCount;
    private decimal _totalSalesAmount;
    private int _paidBillsCount;
    private decimal _paidBillsAmount;
    private int _notReceivedBillsCount;
    private decimal _notReceivedBillsAmount;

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
        set => SetProperty(ref _totalSalesCount, value);
    }

    public int TotalHistoryCount
    {
        get => _totalHistoryCount;
        set => SetProperty(ref _totalHistoryCount, value);
    }

    public int TotalReturnsCount
    {
        get => _totalReturnsCount;
        set => SetProperty(ref _totalReturnsCount, value);
    }

    public int TotalAmendmentsCount
    {
        get => _totalAmendmentsCount;
        set => SetProperty(ref _totalAmendmentsCount, value);
    }

    public decimal TotalSalesAmount
    {
        get => _totalSalesAmount;
        set
        {
            SetProperty(ref _totalSalesAmount, value);
            OnPropertyChanged(nameof(TotalSalesDisplay));
        }
    }

    public string TotalSalesDisplay =>
        $"Amount: {TotalSalesAmount.ToString("C", IndiaCulture)}";

    public int PaidBillsCount
    {
        get => _paidBillsCount;
        set => SetProperty(ref _paidBillsCount, value);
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
        $"Amount: {PaidBillsAmount.ToString("C", IndiaCulture)}";

    public int NotReceivedBillsCount
    {
        get => _notReceivedBillsCount;
        set => SetProperty(ref _notReceivedBillsCount, value);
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
        $"Amount: {NotReceivedBillsAmount.ToString("C", IndiaCulture)}";

    public ICommand LoadDataCommand { get; }
    public ICommand ManualRefreshCommand { get; }
    public ICommand ViewAsSalespersonCommand { get; }
    public ICommand OpenSalespersonCardCommand { get; }
    public ICommand OpenDataEntryCommand { get; }

    public AdminDashboardViewModel(ISalesService salesService, IAliasService aliasService)
    {
        _salesService = salesService;
        _aliasService = aliasService;

        LoadDataCommand = new Command(async () => await LoadDataAsync());
        ManualRefreshCommand = new Command(async () => await RefreshDataAsync());
        ViewAsSalespersonCommand = new Command(async () => await ViewAsSalespersonAsync(SelectedSalesperson));
        OpenSalespersonCardCommand = new Command<SalespersonSummaryCard>(async (card) => await OpenSalespersonCardAsync(card));
        OpenDataEntryCommand = new Command(async () => await Shell.Current.GoToAsync("DataEntryPage"));

        Transactions = new TransactionsList(_salesService, () => Period.Range, () => null); // null = all salespeople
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
            var salesFilter = BuildSalesFilter();
            var salesTotals = await _salesService.GetSalesTotalsAsync(salesFilter);
            var historyTotals = await _salesService.GetSalesHistoryTotalsAsync(salesFilter);
            var returnTotals = await _salesService.GetReturnsTotalsAsync(BuildReturnFilter());
            var amendmentTotals = await _salesService.GetAmendmentsTotalsAsync(BuildAmendmentFilter());
            var paymentTotals = await _salesService.GetPaymentTotalsAsync(salesFilter);

            TotalSalesCount = salesTotals.BillCount;
            TotalSalesAmount = salesTotals.NetSalesSum;
            TotalHistoryCount = historyTotals.BillCount;
            TotalReturnsCount = returnTotals.BillCount;
            TotalAmendmentsCount = amendmentTotals.BillCount;

            PaidBillsCount = paymentTotals.PaidCount;
            PaidBillsAmount = paymentTotals.PaidAmount;
            NotReceivedBillsCount = paymentTotals.NotReceivedCount;
            NotReceivedBillsAmount = paymentTotals.NotReceivedAmount;

            var summaries = await _salesService.GetSalespersonSummariesAsync(salesFilter);
            SalespersonCards.Clear();
            foreach (var card in summaries)
            {
                SalespersonCards.Add(card);
            }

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
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to load admin summary: {ex.Message}";
            Logger.Error("Admin summary error", ex);
        }
        finally
        {
            IsBusy = false;
        }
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
