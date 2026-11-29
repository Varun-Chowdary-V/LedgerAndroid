using System.Collections.ObjectModel;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.Views;

namespace LedgerAndroid.Src.ViewModels;

/// <summary>
/// Priority-2 Analytics Dashboard ViewModel holding Net Sales, Returns, Amendments,
/// Payment Status, Salesperson Performance Carousel (Admin), and full searchable Transactions.
/// Kept separate from the Main PO/GRN Operational Dashboards.
/// </summary>
public sealed class AnalyticsViewModel : BaseViewModel, IQueryAttributable
{
    public const string Route = "AnalyticsPage";
    public const string SalespersonQueryKey = "Salesperson";

    private readonly ISalesService _salesService;
    private readonly ISessionService _sessionService;
    private readonly IAliasService _aliasService;
    private readonly IReportExportService _reportExport;
    private readonly IDashboardPreloadService? _preloadService;

    private long _loadedDataVersion = -1;
    private string? _loadedScopedSalespersonId;
    private Src.Utility.FilterMode _loadedPeriodMode;
    private DateTime? _loadedRangeFrom;
    private DateTime? _loadedRangeTo;
    private bool _loadedCustomApplied;

    private Salesperson? _viewedSalesperson;
    private string? _scopedSalespersonId;
    private bool _isAdminCompanyView;
    private bool _canExport;
    private string _headerTitle = "Analytics Dashboard";
    private string _headerSubtitle = "Sales, Returns, Amendments & GRN / Payment Status";
    private int _totalSalesCount;
    private decimal _totalSalesAmount;
    private int _totalReturnsCount;
    private decimal _totalReturnsAmount;
    private int _totalAmendmentsCount;
    private decimal _totalAmendmentsAmount;
    private int _paidBillsCount;
    private decimal _paidBillsAmount;
    private int _notReceivedBillsCount;
    private decimal _notReceivedBillsAmount;
    private bool _isCustomNoData;
    private bool _isInitialLoading = true;
    private string _customEmptyTitle = "No data";
    private string _customEmptySubtitle = "No matching records in the selected custom range.";
    private double _salespersonCardWidth = 280;
    private double _salespersonCarouselHeight = 194;
    private string? _exportMessage;
    private string? _exportedFilePath;

    public event Action? ScrollToTransactionsRequested;
    public event Action? SalespersonCardsReloaded;

    public ObservableRangeCollection<SalespersonSummaryCard> SalespersonCards { get; } = new();
    public PeriodSelector Period { get; } = new();
    public TransactionsList Transactions { get; }

    public bool IsAdminCompanyView
    {
        get => _isAdminCompanyView;
        private set => SetProperty(ref _isAdminCompanyView, value);
    }

    public bool CanExport
    {
        get => _canExport;
        private set => SetProperty(ref _canExport, value);
    }

    public string? ExportMessage
    {
        get => _exportMessage;
        private set
        {
            if (SetProperty(ref _exportMessage, value))
                OnPropertyChanged(nameof(HasExportMessage));
        }
    }

    public bool HasExportMessage => !string.IsNullOrWhiteSpace(ExportMessage);

    public string? ExportedFilePath
    {
        get => _exportedFilePath;
        private set
        {
            if (SetProperty(ref _exportedFilePath, value))
                OnPropertyChanged(nameof(HasExportedFile));
        }
    }

    public bool HasExportedFile => !string.IsNullOrWhiteSpace(ExportedFilePath) && File.Exists(ExportedFilePath);

    public string HeaderTitle
    {
        get => _headerTitle;
        private set => SetProperty(ref _headerTitle, value);
    }

    public string HeaderSubtitle
    {
        get => _headerSubtitle;
        private set => SetProperty(ref _headerSubtitle, value);
    }

    public decimal NetSalesAmount => _totalSalesAmount + _totalReturnsAmount;

    public string TotalSalesDisplay =>
        Period.IsCustomMode && _totalSalesCount == 0 && _totalReturnsCount == 0
            ? "No data"
            : CurrencyFormatter.Format(NetSalesAmount);

    public string TotalSalesCountDisplay =>
        Period.IsCustomMode && _totalSalesCount == 0 && _totalReturnsCount == 0
            ? "No sales in selected range"
            : _totalReturnsAmount < 0
                ? $"Gross {CurrencyFormatter.Format(_totalSalesAmount)} · Returns {CurrencyFormatter.Format(_totalReturnsAmount)} · {_totalSalesCount:N0} bills"
                : $"Gross {CurrencyFormatter.Format(_totalSalesAmount)} · {_totalSalesCount:N0} bills recorded";

    public string TotalReturnsDisplay =>
        Period.IsCustomMode && _totalReturnsCount == 0 ? "No data" : CurrencyFormatter.Format(_totalReturnsAmount);

    public string TotalReturnsCountDisplay =>
        Period.IsCustomMode && _totalReturnsCount == 0 ? "No returns" : $"{_totalReturnsCount:N0} return bills";

    public string TotalAmendmentsDisplay =>
        Period.IsCustomMode && _totalAmendmentsCount == 0 ? "No data" : CurrencyFormatter.Format(_totalAmendmentsAmount);

    public string TotalAmendmentsCountDisplay =>
        Period.IsCustomMode && _totalAmendmentsCount == 0 ? "No amendments" : $"{_totalAmendmentsCount:N0} entries";

    public string PaidBillsDisplay =>
        Period.IsCustomMode && _paidBillsCount == 0 ? "No data" : CurrencyFormatter.Format(_paidBillsAmount);

    public string PaidBillsCountDisplay =>
        Period.IsCustomMode && _paidBillsCount == 0 ? "No paid bills" : $"{_paidBillsCount:N0} bills";

    public string NotReceivedBillsDisplay =>
        Period.IsCustomMode && _notReceivedBillsCount == 0 ? "No data" : CurrencyFormatter.Format(_notReceivedBillsAmount);

    public string NotReceivedBillsCountDisplay =>
        Period.IsCustomMode && _notReceivedBillsCount == 0 ? "No pending bills" : $"{_notReceivedBillsCount:N0} bills";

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

    public string CustomEmptyTitle { get => _customEmptyTitle; private set => SetProperty(ref _customEmptyTitle, value); }
    public string CustomEmptySubtitle { get => _customEmptySubtitle; private set => SetProperty(ref _customEmptySubtitle, value); }

    public double SalespersonCardWidth { get => _salespersonCardWidth; set => SetProperty(ref _salespersonCardWidth, value); }
    public double SalespersonCarouselHeight { get => _salespersonCarouselHeight; set => SetProperty(ref _salespersonCarouselHeight, value); }

    public ICommand ManualRefreshCommand { get; }
    public ICommand ExportAnalyticsCommand { get; }
    public ICommand OpenExportedReportCommand { get; }
    public ICommand DismissExportMessageCommand { get; }
    public ICommand FilterTransactionsCommand { get; }
    public ICommand OpenSalespersonCardCommand { get; }

    public AnalyticsViewModel(
        ISalesService salesService,
        ISessionService sessionService,
        IAliasService aliasService,
        IReportExportService reportExport,
        IDashboardPreloadService? preloadService = null)
    {
        _salesService = salesService;
        _sessionService = sessionService;
        _aliasService = aliasService;
        _reportExport = reportExport;
        _preloadService = preloadService;

        ManualRefreshCommand = new Command(async () => await RefreshDataAsync());
        ExportAnalyticsCommand = new Command(async () => await ExportAnalyticsAsync());
        OpenExportedReportCommand = new Command(async () => await OpenExportedReportAsync());
        DismissExportMessageCommand = new Command(() =>
        {
            ExportMessage = null;
            ExportedFilePath = null;
        });
        FilterTransactionsCommand = new Command<string>(async key => await FilterTransactionsAsync(key));
        OpenSalespersonCardCommand = new Command<SalespersonSummaryCard>(async card => await OpenSalespersonCardAsync(card));

        Transactions = new TransactionsList(
            _salesService,
            () => Period.Range,
            () => _scopedSalespersonId,
            () => Period.IsCustomMode && !Period.HasCustomApplied);

        Period.Changed += () => _ = LoadDataAsync();
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _viewedSalesperson = query.TryGetValue(SalespersonQueryKey, out var value)
            ? value as Salesperson
            : null;
        _ = LoadDataAsync();
    }

    public async Task LoadDataAsync(bool forceReload = false)
    {
        ErrorMessage = null;

        try
        {
            var session = await _sessionService.RestoreSessionAsync();
            CanExport = session?.Role == Role.Admin;
            if (_viewedSalesperson != null)
            {
                _scopedSalespersonId = _viewedSalesperson.Id.Trim().ToUpperInvariant();
                IsAdminCompanyView = false;
                HeaderTitle = $"Analytics · {_viewedSalesperson.DisplayName}";
                HeaderSubtitle = $"{_viewedSalesperson.Id} · Sales, Returns, Amendments & GRN / Payments";
            }
            else if (session?.Role == Role.Salesperson)
            {
                _scopedSalespersonId = session.LinkedSalespersonId?.Trim().ToUpperInvariant();
                IsAdminCompanyView = false;
                HeaderTitle = "My Analytics";
                HeaderSubtitle = "Sales, Returns, Amendments & GRN / Payment Status";
            }
            else
            {
                _scopedSalespersonId = null;
                IsAdminCompanyView = session?.Role == Role.Admin;
                HeaderTitle = "Analytics Dashboard";
                HeaderSubtitle = "Sales, Returns, Amendments & GRN / Payment Status (2nd Priority)";
            }

            var (from, to) = Period.Range;
            var currentVersion = _salesService.DataVersion;
            if (!forceReload &&
                _loadedDataVersion == currentVersion &&
                string.Equals(_loadedScopedSalespersonId, _scopedSalespersonId, StringComparison.OrdinalIgnoreCase) &&
                _loadedPeriodMode == Period.Mode &&
                _loadedRangeFrom == from &&
                _loadedRangeTo == to &&
                _loadedCustomApplied == Period.HasCustomApplied)
            {
                IsInitialLoading = false;
                return;
            }

            IsBusy = true;

            if (!forceReload &&
                _viewedSalesperson == null &&
                session != null &&
                _preloadService != null &&
                _preloadService.TryConsumeAnalytics(session.Username, session.Role, _scopedSalespersonId, Period, currentVersion, out var preloaded) &&
                preloaded != null)
            {
                Period.SetAvailableMonths(preloaded.AvailableMonths);
                var a = preloaded.Analytics;
                _totalSalesCount = a.SalesTotals.BillCount;
                _totalSalesAmount = a.SalesTotals.NetSalesSum;
                _totalReturnsCount = a.ReturnsTotals.BillCount;
                _totalReturnsAmount = a.ReturnsTotals.NetSalesSum;
                _totalAmendmentsCount = a.AmendmentsTotals.BillCount;
                _totalAmendmentsAmount = a.AmendmentsTotals.NetSalesSum;
                _paidBillsCount = a.PaymentTotals.PaidCount;
                _paidBillsAmount = a.PaymentTotals.PaidAmount;
                _notReceivedBillsCount = a.PaymentTotals.NotReceivedCount;
                _notReceivedBillsAmount = a.PaymentTotals.NotReceivedAmount;

                if (IsAdminCompanyView)
                    SalespersonCards.ReplaceRange(preloaded.SalespersonSummaries);
                else
                    SalespersonCards.Clear();

                IsCustomNoData = false;
                CustomEmptyTitle = "No data";
                CustomEmptySubtitle = "No sales, returns, or amendments found in the selected custom date range.";

                RefreshSummaryDisplayProperties();
                Transactions.ApplyPreloadedFirstPage(a.SalesAndReturnsPage1, a.CombinedSalesAndReturnsTotals);
                SalespersonCardsReloaded?.Invoke();
                RecordLoadedState(currentVersion, _scopedSalespersonId, from, to);
                return;
            }

            var availableMonths = await Task.Run(() => _salesService.GetAvailableMonthsAsync(_scopedSalespersonId));
            Period.SetAvailableMonths(availableMonths);

            if (Period.IsCustomMode && !Period.HasCustomApplied)
            {
                _totalSalesCount = 0;
                _totalSalesAmount = 0;
                _totalReturnsCount = 0;
                _totalReturnsAmount = 0;
                _totalAmendmentsCount = 0;
                _totalAmendmentsAmount = 0;
                _paidBillsCount = 0;
                _paidBillsAmount = 0;
                _notReceivedBillsCount = 0;
                _notReceivedBillsAmount = 0;
                SalespersonCards.Clear();
                CustomEmptyTitle = "No data";
                CustomEmptySubtitle = "Pick From and To dates above, then tap Apply.";
                IsCustomNoData = true;
                RefreshSummaryDisplayProperties();
                await Transactions.ReloadAsync();
                SalespersonCardsReloaded?.Invoke();
                RecordLoadedState(currentVersion, _scopedSalespersonId, from, to);
                return;
            }

            (from, to) = Period.Range;
            var salesFilter = new SalesFilter
            {
                SalespersonId = _scopedSalespersonId,
                DateFrom = from,
                DateTo = to
            };
            var returnFilter = new ReturnFilter
            {
                SalespersonId = _scopedSalespersonId,
                DateFrom = from,
                DateTo = to
            };
            var amendmentFilter = new AmendmentFilter
            {
                SalespersonId = _scopedSalespersonId,
                DateFrom = from,
                DateTo = to
            };

            var salesTotalsTask = Task.Run(() => _salesService.GetSalesTotalsAsync(salesFilter));
            var returnTotalsTask = Task.Run(() => _salesService.GetReturnsTotalsAsync(returnFilter));
            var amendmentTotalsTask = Task.Run(() => _salesService.GetAmendmentsTotalsAsync(amendmentFilter));
            var paymentTotalsTask = Task.Run(() => _salesService.GetPaymentTotalsAsync(salesFilter));
            var summariesTask = IsAdminCompanyView
                ? Task.Run(() => _salesService.GetSalespersonSummariesAsync(salesFilter))
                : Task.FromResult<IReadOnlyList<SalespersonSummaryCard>>(Array.Empty<SalespersonSummaryCard>());

            await Task.WhenAll(salesTotalsTask, returnTotalsTask, amendmentTotalsTask, paymentTotalsTask, summariesTask);

            var salesTotals = await salesTotalsTask;
            var returnTotals = await returnTotalsTask;
            var amendmentTotals = await amendmentTotalsTask;
            var paymentTotals = await paymentTotalsTask;

            _totalSalesCount = salesTotals.BillCount;
            _totalSalesAmount = salesTotals.NetSalesSum;
            _totalReturnsCount = returnTotals.BillCount;
            _totalReturnsAmount = returnTotals.NetSalesSum;
            _totalAmendmentsCount = amendmentTotals.BillCount;
            _totalAmendmentsAmount = amendmentTotals.NetSalesSum;
            _paidBillsCount = paymentTotals.PaidCount;
            _paidBillsAmount = paymentTotals.PaidAmount;
            _notReceivedBillsCount = paymentTotals.NotReceivedCount;
            _notReceivedBillsAmount = paymentTotals.NotReceivedAmount;

            if (IsAdminCompanyView)
            {
                var summaries = await summariesTask;
                var cardsToShow = Period.IsCustomMode
                    ? summaries.Where(c => c.BillCount != 0 || c.ReturnsCount != 0).ToList()
                    : summaries;
                SalespersonCards.ReplaceRange(cardsToShow);
            }
            else
            {
                SalespersonCards.Clear();
            }

            IsCustomNoData = Period.IsCustomMode && _totalSalesCount == 0 && _totalReturnsCount == 0 && _totalAmendmentsCount == 0;
            CustomEmptyTitle = "No data";
            CustomEmptySubtitle = "No sales, returns, or amendments found in the selected custom date range.";

            RefreshSummaryDisplayProperties();
            await Transactions.ReloadAsync();
            SalespersonCardsReloaded?.Invoke();
            RecordLoadedState(_salesService.DataVersion, _scopedSalespersonId, from, to);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to load analytics: {ex.Message}";
            Logger.Error("Analytics load error", ex);
        }
        finally
        {
            IsInitialLoading = false;
            IsBusy = false;
        }
    }

    private void RecordLoadedState(long version, string? scopedSpId, DateTime? from, DateTime? to)
    {
        _loadedDataVersion = version;
        _loadedScopedSalespersonId = scopedSpId;
        _loadedPeriodMode = Period.Mode;
        _loadedRangeFrom = from;
        _loadedRangeTo = to;
        _loadedCustomApplied = Period.HasCustomApplied;
    }

    private async Task RefreshDataAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            _preloadService?.Invalidate();
            _loadedDataVersion = -1;
            var result = await _salesService.RefreshAsync();
            if (result.Success)
                await LoadDataAsync(forceReload: true);
            else
                ErrorMessage = result.ErrorMessage;
        }
        finally
        {
            IsInitialLoading = false;
            IsBusy = false;
        }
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

    private async Task OpenSalespersonCardAsync(SalespersonSummaryCard? card)
    {
        if (card == null || string.IsNullOrWhiteSpace(card.Id))
            return;

        var sp = _aliasService.GetSalespersonById(card.Id) ?? new Salesperson
        {
            Id = card.Id,
            DisplayName = card.DisplayName
        };

        await Shell.Current.GoToAsync(SalespersonDashboardViewModel.ViewAsRoute, new Dictionary<string, object>
        {
            [SalespersonDashboardViewModel.SalespersonQueryKey] = sp
        });
    }

    private async Task ExportAnalyticsAsync()
    {
        if (IsBusy)
            return;

        ErrorMessage = null;
        ExportMessage = null;
        ExportedFilePath = null;

        try
        {
            var (from, to) = Period.Range;
            var bounds = await _salesService.GetLedgerDateBoundsAsync(_scopedSalespersonId);
            var options = await ExportReportModalPage.PromptAsync(
                from,
                to,
                bounds,
                _viewedSalesperson?.DisplayWithId);

            if (options == null)
                return;

            IsBusy = true;
            var result = await ExportReportModalPage.ExecuteExportAsync(
                _salesService,
                _reportExport,
                options,
                _scopedSalespersonId,
                _viewedSalesperson?.DisplayWithId);

            if (!result.Success)
            {
                ErrorMessage = result.ErrorMessage;
                return;
            }

            ExportedFilePath = result.FilePath;
            ExportMessage = result.Message;

#if !WINDOWS
            if (!string.IsNullOrWhiteSpace(result.FilePath))
                await _reportExport.OpenOrShareFileAsync(result.FilePath);
#endif
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to export Excel report: {ex.Message}";
            Logger.Error("ExportAnalyticsAsync failed", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task OpenExportedReportAsync()
    {
        if (string.IsNullOrWhiteSpace(ExportedFilePath))
            return;

        var res = await _reportExport.OpenOrShareFileAsync(ExportedFilePath);
        if (!res.Success)
            ErrorMessage = res.ErrorMessage;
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
}
