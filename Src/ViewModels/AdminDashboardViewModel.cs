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
        ViewAsSalespersonCommand = new Command<Salesperson>(async (sp) => await ViewAsSalespersonAsync(sp));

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

    public async Task LoadDataAsync()
    {
        IsBusy = true;
        ErrorMessage = null;

        try
        {
            var salesTotals = await _salesService.GetSalesTotalsAsync(new SalesFilter());
            var historyTotals = await _salesService.GetSalesHistoryTotalsAsync(new SalesFilter());
            var returnTotals = await _salesService.GetReturnsTotalsAsync(new ReturnFilter());
            var amendmentTotals = await _salesService.GetAmendmentsTotalsAsync(new AmendmentFilter());

            TotalSalesCount = salesTotals.BillCount;
            TotalSalesAmount = salesTotals.NetSalesSum;
            TotalHistoryCount = historyTotals.BillCount;
            TotalReturnsCount = returnTotals.BillCount;
            TotalAmendmentsCount = amendmentTotals.BillCount;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to load admin summary: {ex.Message}";
            Logger.Error("Admin summary error",ex);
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
            Logger.Error( "Refresh error",ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ViewAsSalespersonAsync(Salesperson salesperson)
    {
        IsBusy = true;
        ErrorMessage = null;

        try
        {
            var salespersonCanonical = salesperson.CanonicalName;
            var salesFilter = new SalesFilter { SalespersonCanonical = salespersonCanonical };
            var returnFilter = new ReturnFilter { SalespersonCanonical = salespersonCanonical };

            var salesResult = await _salesService.GetSalesAsync(salesFilter);
            var returnsResult = await _salesService.GetReturnsAsync(returnFilter);
            int SalesCount = salesResult.TotalCount;
            decimal SalesAmount = salesResult.Items.Sum(s => s.NetSales);

            int ReturnsCount = returnsResult.TotalCount;
            decimal ReturnsAmount = returnsResult.Items.Sum(r => r.NetSales);

            // Navigate to salesperson dashboard with filtered data
            await Shell.Current.GoToAsync($"//SalesDashboard");
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to load salesperson dashboard: {ex.Message}";
            Logger.Error("View-as salesperson error", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}