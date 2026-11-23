using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;

namespace LedgerAndroid.Src.ViewModels;

public class AdminDashboardViewModel : BaseViewModel
{
    private readonly ISalesService _salesService;
    private readonly IAliasService _aliasService;
    private Salesperson? _selectedSalesperson;
    private DateTime? _lastUpdated;
    private int _totalSalesCount;
    private int _totalHistoryCount;
    private int _totalReturnsCount;
    private int _totalAmendmentsCount;
    private decimal _totalSalesAmount;

    public ObservableCollection<Salesperson> Salespeople { get; } = new();

    /// <summary>All time / Monthly / Financial year / Custom filter (bound to PeriodFilterView).</summary>
    public PeriodSelector Period { get; } = new();

    /// <summary>Transactions list at the bottom of the page (Sales / Returns / Amendments).</summary>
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
        $"Amount: {TotalSalesAmount.ToString("C", new CultureInfo("en-IN"))}";

    public ICommand LoadDataCommand { get; }
    public ICommand ManualRefreshCommand { get; }
    public ICommand ViewAsSalespersonCommand { get; }

    public AdminDashboardViewModel(ISalesService salesService, IAliasService aliasService)
    {
        _salesService = salesService;
        _aliasService = aliasService;

        LoadDataCommand = new Command(async () => await LoadDataAsync());
        ManualRefreshCommand = new Command(async () => await RefreshDataAsync());
        ViewAsSalespersonCommand = new Command(async () => await ViewAsSalespersonAsync(SelectedSalesperson));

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
    // The service filters on DateFrom / DateTo.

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
            var salesTotals = await _salesService.GetSalesTotalsAsync(BuildSalesFilter());
            var historyTotals = await _salesService.GetSalesHistoryTotalsAsync(BuildSalesFilter());
            var returnTotals = await _salesService.GetReturnsTotalsAsync(BuildReturnFilter());
            var amendmentTotals = await _salesService.GetAmendmentsTotalsAsync(BuildAmendmentFilter());

            TotalSalesCount = salesTotals.BillCount;
            TotalSalesAmount = salesTotals.NetSalesSum;
            TotalHistoryCount = historyTotals.BillCount;
            TotalReturnsCount = returnTotals.BillCount;
            TotalAmendmentsCount = amendmentTotals.BillCount;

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

    private async Task ViewAsSalespersonAsync(Salesperson? salesperson)
    {
        if (salesperson is null)
        {
            ErrorMessage = "Please select a salesperson first";
            Logger.Info("No salesperson selected");
            return;
        }

        ErrorMessage = null;

        try
        {
            // Pushed (relative) navigation so the Salesperson page gets a Back button / back arrow.
            // Its view model receives the Salesperson via IQueryAttributable.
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
