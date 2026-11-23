using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using System.Globalization;
using System.Windows.Input;

namespace LedgerAndroid.Src.ViewModels;

public class SalespersonDashboardViewModel : BaseViewModel, IQueryAttributable
{
    /// <summary>Navigation parameter key used when an admin opens this page "as" a salesperson.</summary>
    public const string SalespersonQueryKey = "Salesperson";

    /// <summary>Pushed route (registered in AppShell) the admin uses to open this page as a salesperson.</summary>
    public const string ViewAsRoute = "ViewSalesperson";

    private static readonly CultureInfo IndiaCulture = new("en-IN");

    private readonly ISalesService _salesService;
    private readonly ISessionService _sessionService;

    private Salesperson? _viewedSalesperson;   // set when an admin is viewing as a salesperson
    private string _salespersonName = string.Empty;
    private int _salesCount;
    private decimal _salesAmount;
    private int _returnsCount;
    private decimal _returnsAmount;
    private int _paidBillsCount;
    private int _unpaidBillsCount;

    /// <summary>All time / Monthly / Financial year / Custom filter (bound to PeriodFilterView).</summary>
    public PeriodSelector Period { get; } = new();

    /// <summary>Transactions list at the bottom of the page (Sales / Returns / Amendments).</summary>
    public TransactionsList Transactions { get; }

    private string? _canonical;   // salesperson whose data is being shown

    public string SalespersonName
    {
        get => _salespersonName;
        private set => SetProperty(ref _salespersonName, value);
    }

    public int SalesCount
    {
        get => _salesCount;
        set => SetProperty(ref _salesCount, value);
    }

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

    /// <summary>True when an admin opened this page from the admin dashboard (shows the Back button).</summary>
    public bool CanGoBack => _viewedSalesperson is not null;

    public ICommand LoadDataCommand { get; }
    public ICommand GoBackCommand { get; }

    public SalespersonDashboardViewModel(ISalesService salesService, ISessionService sessionService)
    {
        _salesService = salesService;
        _sessionService = sessionService;

        LoadDataCommand = new Command(async () => await LoadDataAsync());
        GoBackCommand = new Command(async () => await Shell.Current.GoToAsync(".."));
        Transactions = new TransactionsList(_salesService, () => Period.Range, () => _canonical);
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
    }

    public async Task LoadDataAsync()
    {
        IsBusy = true;
        ErrorMessage = null;

        try
        {
            // Who are we showing? Admin's "view as" selection wins; otherwise the logged-in salesperson.
            string? canonical;
            if (_viewedSalesperson is not null)
            {
                canonical = _viewedSalesperson.CanonicalName;
                SalespersonName = canonical;
            }
            else
            {
                var user = await _sessionService.RestoreSessionAsync();
                canonical = user?.LinkedSalesperson;
                SalespersonName = user?.LinkedSalesperson ?? user?.Username ?? string.Empty;
            }

            // Never fall back to "everyone's data" if no salesperson is linked to this account.
            if (string.IsNullOrWhiteSpace(canonical))
            {
                _canonical = null;
                ErrorMessage = "No salesperson is linked to this account.";
                return;
            }
            _canonical = canonical;

            var (from, to) = Period.Range;
            var salesFilter = new SalesFilter
            {
                SalespersonCanonical = canonical,
                DateFrom = from,
                DateTo = to,
                PageSize = int.MaxValue   // need every matching bill for paid / unpaid counts
            };
            var returnFilter = new ReturnFilter
            {
                SalespersonCanonical = canonical,
                DateFrom = from,
                DateTo = to
            };

            // Totals cover ALL matching rows (not just the first page of 50).
            var salesTotals = await _salesService.GetSalesTotalsAsync(salesFilter);
            var returnTotals = await _salesService.GetReturnsTotalsAsync(returnFilter);
            var sales = await _salesService.GetSalesAsync(salesFilter);

            SalesCount = salesTotals.BillCount;
            SalesAmount = salesTotals.NetSalesSum;

            ReturnsCount = returnTotals.BillCount;
            ReturnsAmount = returnTotals.NetSalesSum;

            PaidBillsCount = sales.Items.Count(s => s.PaymentStatus == PaymentStatus.Paid);
            UnpaidBillsCount = sales.Items.Count(s => s.PaymentStatus == PaymentStatus.NotRecorded);

            await Transactions.ReloadAsync();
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
