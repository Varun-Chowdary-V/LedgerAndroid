using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;

namespace LedgerAndroid.Src.ViewModels;

public class SalespersonDashboardViewModel : BaseViewModel
{
    private readonly ISalesService _salesService;
    private readonly User _currentUser;
    private int _salesCount;
    private decimal _salesAmount;
    private int _returnsCount;
    private decimal _returnsAmount;
    private int _paidBillsCount;
    private int _unpaidBillsCount;

    public string SalespersonName => _currentUser.LinkedSalesperson ?? _currentUser.Username;

    public int SalesCount
    {
        get => _salesCount;
        set => SetProperty(ref _salesCount, value);
    }

    private static readonly CultureInfo IndiaCulture = new("en-IN");

    public decimal SalesAmount
    {
        get => _salesAmount;
        set
        {
            SetProperty(ref _salesAmount, value);
            OnPropertyChanged(nameof(SalesAmountDisplay));
        }
    }

    public decimal ReturnsAmount
    {
        get => _returnsAmount;
        set
        {
            SetProperty(ref _returnsAmount, value);
            OnPropertyChanged(nameof(ReturnsAmountDisplay));
        }
    }

    public string SalesAmountDisplay =>
        $"Total: {SalesAmount.ToString("C", IndiaCulture)}";

    public string ReturnsAmountDisplay =>
        $"Total: {ReturnsAmount.ToString("C", IndiaCulture)}";

    public int ReturnsCount
    {
        get => _returnsCount;
        set => SetProperty(ref _returnsCount, value);
    }


    public int PaidBillsCount
    {
        get => _paidBillsCount;
        set => SetProperty(ref _paidBillsCount, value);
    }

    public int UnpaidBillsCount
    {
        get => _unpaidBillsCount;
        set => SetProperty(ref _unpaidBillsCount, value);
    }

    public ICommand LoadDataCommand { get; }

    public SalespersonDashboardViewModel(ISalesService salesService, User currentUser)
    {
        _salesService = salesService;
        _currentUser = currentUser;

        LoadDataCommand = new Command(async () => await LoadDataAsync());
    }

    public async Task LoadDataAsync()
    {
        IsBusy = true;
        ErrorMessage = null;

        try
        {
            var salespersonCanonical = _currentUser.LinkedSalesperson;

            var salesFilter = new SalesFilter { SalespersonCanonical = salespersonCanonical };
            var returnFilter = new ReturnFilter { SalespersonCanonical = salespersonCanonical };

            var salesResult = await _salesService.GetSalesAsync(salesFilter);
            var returnsResult = await _salesService.GetReturnsAsync(returnFilter);

            SalesCount = salesResult.TotalCount;
            SalesAmount = salesResult.Items.Sum(s => s.NetSales);

            ReturnsCount = returnsResult.TotalCount;
            ReturnsAmount = returnsResult.Items.Sum(r => r.NetSales);

            PaidBillsCount = salesResult.Items.Count(s => s.PaymentStatus == PaymentStatus.Paid);
            UnpaidBillsCount = salesResult.Items.Count(s => s.PaymentStatus == PaymentStatus.NotRecorded);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to load dashboard: {ex.Message}";
            Logger.Error("Salesperson dashboard error", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}