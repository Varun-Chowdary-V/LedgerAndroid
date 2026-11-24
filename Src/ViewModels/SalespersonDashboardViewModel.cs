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
    private readonly IAliasService _aliasService;

    private Salesperson? _viewedSalesperson;   // set when an admin is viewing as a salesperson
    private string _salespersonName = string.Empty;
    private int _salesCount;
    private decimal _salesAmount;
    private int _historyCount;
    private decimal _historyAmount;
    private int _returnsCount;
    private decimal _returnsAmount;
    private int _amendmentsCount;
    private decimal _amendmentsAmount;
    private int _paidBillsCount;
    private decimal _paidBillsAmount;
    private int _unpaidBillsCount;
    private decimal _notReceivedBillsAmount;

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

    public string SalesAmountDisplay =>
        $"Total: {SalesAmount.ToString("C", IndiaCulture)}";

    public int HistoryCount
    {
        get => _historyCount;
        set => SetProperty(ref _historyCount, value);
    }

    public decimal HistoryAmount
    {
        get => _historyAmount;
        set
        {
            SetProperty(ref _historyAmount, value);
            OnPropertyChanged(nameof(HistoryAmountDisplay));
        }
    }

    public string HistoryAmountDisplay =>
        $"Total: {HistoryAmount.ToString("C", IndiaCulture)}";

    public int ReturnsCount
    {
        get => _returnsCount;
        set => SetProperty(ref _returnsCount, value);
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

    public string ReturnsAmountDisplay =>
        $"Total: {ReturnsAmount.ToString("C", IndiaCulture)}";

    public int AmendmentsCount
    {
        get => _amendmentsCount;
        set => SetProperty(ref _amendmentsCount, value);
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
        $"Total: {AmendmentsAmount.ToString("C", IndiaCulture)}";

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

    public int UnpaidBillsCount
    {
        get => _unpaidBillsCount;
        set => SetProperty(ref _unpaidBillsCount, value);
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

    /// <summary>True when an admin opened this page from the admin dashboard (shows the Back button).</summary>
    public bool CanGoBack => _viewedSalesperson is not null;

    public ICommand LoadDataCommand { get; }
    public ICommand GoBackCommand { get; }
    public ICommand OpenDataEntryCommand { get; }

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
        Transactions = new TransactionsList(_salesService, () => Period.Range, () => _salespersonId);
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
            var historyTotals = await _salesService.GetSalesHistoryTotalsAsync(salesFilter);
            var returnTotals = await _salesService.GetReturnsTotalsAsync(returnFilter);
            var amendmentTotals = await _salesService.GetAmendmentsTotalsAsync(amendmentFilter);
            var paymentTotals = await _salesService.GetPaymentTotalsAsync(salesFilter);

            SalesCount = salesTotals.BillCount;
            SalesAmount = salesTotals.NetSalesSum;

            HistoryCount = historyTotals.BillCount;
            HistoryAmount = historyTotals.NetSalesSum;

            ReturnsCount = returnTotals.BillCount;
            ReturnsAmount = returnTotals.NetSalesSum;

            AmendmentsCount = amendmentTotals.BillCount;
            AmendmentsAmount = amendmentTotals.NetSalesSum;

            PaidBillsCount = paymentTotals.PaidCount;
            PaidBillsAmount = paymentTotals.PaidAmount;
            UnpaidBillsCount = paymentTotals.NotReceivedCount;
            NotReceivedBillsAmount = paymentTotals.NotReceivedAmount;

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
