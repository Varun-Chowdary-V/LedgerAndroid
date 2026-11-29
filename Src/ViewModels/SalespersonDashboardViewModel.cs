using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using System.Windows.Input;

namespace LedgerAndroid.Src.ViewModels;

/// <summary>
/// Salesperson Main Dashboard (Priority 1): PO &amp; GRN collection for selected parties
/// (after stock is delivered). Priority-2 metrics (Net Sales, Returns, Amendments, Payments)
/// live on the separate Analytics Dashboard.
/// </summary>
public class SalespersonDashboardViewModel : BaseViewModel, IQueryAttributable
{
    public const string SalespersonQueryKey = "Salesperson";
    public const string ViewAsRoute = "ViewSalesperson";

    private readonly ISalesService _salesService;
    private readonly ISessionService _sessionService;
    private readonly IAliasService _aliasService;
    private readonly IDashboardPreloadService? _preloadService;

    private long _loadedDataVersion = -1;
    private string? _loadedSalespersonId;
    private Src.Utility.FilterMode _loadedPeriodMode;
    private DateTime? _loadedRangeFrom;
    private DateTime? _loadedRangeTo;
    private bool _loadedCustomApplied;
    private bool _loadedShowOldPending;

    private Salesperson? _viewedSalesperson;
    private string? _salespersonId;
    private string? _actingAdminUsername;
    private string _salespersonName = string.Empty;
    private int _requiredBillsCount;
    private int _pendingDeliveredCount;
    private decimal _pendingDeliveredAmount;
    private int _awaitingDeliveryCount;
    private decimal _awaitingDeliveryAmount;
    private int _collectedCount;
    private decimal _collectedAmount;
    private int _oldPendingCount;
    private decimal _oldPendingAmount;
    private bool _isCustomNoData;
    private bool _isInitialLoading = true;
    private bool _showOldPending;
    private string _customEmptyTitle = "No data";
    private string _customEmptySubtitle = "No matching records in the selected custom range.";

    public event Action? ScrollToDocumentsRequested;
    public event Action? ScrollToOldPendingRequested;

    public bool ShowOldPending
    {
        get => _showOldPending;
        private set
        {
            if (SetProperty(ref _showOldPending, value))
                OnPropertyChanged(nameof(OldPendingToggleButtonText));
        }
    }

    public string OldPendingToggleButtonText => ShowOldPending
        ? "Hide Old PO / GRN"
        : "Show Old PO / GRN";

    public PeriodSelector Period { get; } = new();
    public DocumentTrackingList Documents { get; }
    public DocumentTrackingList OldDocuments { get; }

    public string SalespersonName
    {
        get => _salespersonName;
        private set => SetProperty(ref _salespersonName, value);
    }

    public string PendingDeliveredDisplay =>
        Period.IsCustomMode && _pendingDeliveredCount == 0 ? "No data" : CurrencyFormatter.Format(_pendingDeliveredAmount);
    public string PendingDeliveredCountDisplay =>
        Period.IsCustomMode && _pendingDeliveredCount == 0
            ? "No pending bills"
            : $"{_pendingDeliveredCount:N0} delivered bills (≤ 1 mo) needing PO / GRN";

    public string AwaitingDeliveryDisplay =>
        Period.IsCustomMode && _awaitingDeliveryCount == 0 ? "₹0" : CurrencyFormatter.Format(_awaitingDeliveryAmount);
    public string AwaitingDeliveryCountDisplay =>
        $"{_awaitingDeliveryCount:N0} not delivered (≤ 1 mo)";

    public string CollectedDisplay =>
        Period.IsCustomMode && _collectedCount == 0 ? "₹0" : CurrencyFormatter.Format(_collectedAmount);
    public string CollectedCountDisplay =>
        $"{_collectedCount:N0} bills collected";

    public string OldPendingDisplay =>
        Period.IsCustomMode && _oldPendingCount == 0 ? "₹0" : CurrencyFormatter.Format(_oldPendingAmount);
    public string OldPendingCountDisplay =>
        $"{_oldPendingCount:N0} bills older than 1 month still pending";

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

    /// <summary>True when an admin opened this page via "View-as".</summary>
    public bool CanGoBack => _viewedSalesperson is not null;

    public string RefreshButtonText => IsBusy ? "Refreshing..." : "Refresh";

    public override bool IsBusy
    {
        get => base.IsBusy;
        set
        {
            if (base.IsBusy != value)
            {
                base.IsBusy = value;
                OnPropertyChanged(nameof(RefreshButtonText));
            }
        }
    }

    public ICommand LoadDataCommand { get; }
    public ICommand ManualRefreshCommand { get; }
    public ICommand GoBackCommand { get; }
    public ICommand OpenDataEntryCommand { get; }
    public ICommand OpenPoGrnEntryCommand { get; }
    public ICommand OpenAnalyticsCommand { get; }
    public ICommand FilterDocumentsCommand { get; }
    public ICommand ScrollToOldPendingCommand { get; }
    public ICommand ToggleOldPendingCommand { get; }

    public SalespersonDashboardViewModel(
        ISalesService salesService,
        ISessionService sessionService,
        IAliasService aliasService,
        IDashboardPreloadService? preloadService = null)
    {
        _salesService = salesService;
        _sessionService = sessionService;
        _aliasService = aliasService;
        _preloadService = preloadService;

        LoadDataCommand = new Command(async () => await LoadDataAsync());
        ManualRefreshCommand = new Command(async () => await RefreshDataAsync());
        GoBackCommand = new Command(async () => await Shell.Current.GoToAsync(".."));
        OpenDataEntryCommand = new Command(async () => await Shell.Current.GoToAsync("DataEntryPage"));
        OpenPoGrnEntryCommand = new Command(async () => await Shell.Current.GoToAsync("DataEntryPage", new Dictionary<string, object>
        {
            [DataEntryViewModel.InitialTabQueryKey] = DataEntryViewModel.PoGrnTabIndex
        }));
        OpenAnalyticsCommand = new Command(async () => await OpenAnalyticsAsync());
        FilterDocumentsCommand = new Command<string>(async key => await FilterDocumentsAsync(key));
        ScrollToOldPendingCommand = new Command(async () => await OpenAndScrollToOldPendingAsync());
        ToggleOldPendingCommand = new Command(async () => await ToggleOldPendingAsync());

        Documents = new DocumentTrackingList(
            _salesService,
            () => Period.Range,
            () => _salespersonId,
            () => CanGoBack && !string.IsNullOrWhiteSpace(_actingAdminUsername),
            () => _actingAdminUsername,
            onDataMutatedAsync: () => LoadDataAsync(forceReload: true),
            isUnappliedCustomProvider: () => Period.IsCustomMode && !Period.HasCustomApplied,
            sectionTitle: "PO & GRN Collection — Selected Parties",
            initialFilter: DocumentCollectionFilter.PendingDelivered);

        OldDocuments = new DocumentTrackingList(
            _salesService,
            () => Period.Range,
            () => _salespersonId,
            () => CanGoBack && !string.IsNullOrWhiteSpace(_actingAdminUsername),
            () => _actingAdminUsername,
            onDataMutatedAsync: () => LoadDataAsync(forceReload: true),
            isUnappliedCustomProvider: () => Period.IsCustomMode && !Period.HasCustomApplied,
            sectionTitle: "Old GRN / PO Pending (> 1 Month)",
            initialFilter: DocumentCollectionFilter.AllUncollected,
            olderThanOneMonthFilter: true,
            showStatusPills: false,
            emptyMessage: "No GRN / PO bills older than 1 month pending.");

        Period.Changed += () => _ = LoadDataAsync();
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _viewedSalesperson = query.TryGetValue(SalespersonQueryKey, out var value)
            ? value as Salesperson
            : null;
        OnPropertyChanged(nameof(CanGoBack));
        _ = LoadDataAsync();
    }

    public async Task LoadDataAsync(bool forceReload = false)
    {
        ErrorMessage = null;

        try
        {
            var session = await _sessionService.RestoreSessionAsync();
            _actingAdminUsername = session?.Role == Role.Admin ? session.Username : null;

            string? spId;
            if (_viewedSalesperson is not null)
            {
                spId = _viewedSalesperson.Id?.Trim().ToUpperInvariant();
                SalespersonName = _viewedSalesperson.DisplayWithId;
            }
            else
            {
                spId = session?.LinkedSalespersonId?.Trim().ToUpperInvariant();
                var sp = !string.IsNullOrWhiteSpace(spId) ? _aliasService.GetSalespersonById(spId) : null;
                SalespersonName = sp?.DisplayWithId ?? spId ?? session?.Username ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(spId))
            {
                _salespersonId = null;
                ErrorMessage = "No salesperson ID is linked to this account.";
                return;
            }
            _salespersonId = spId;

            var (from, to) = Period.Range;
            var currentVersion = _salesService.DataVersion;
            if (!forceReload &&
                _loadedDataVersion == currentVersion &&
                string.Equals(_loadedSalespersonId, spId, StringComparison.OrdinalIgnoreCase) &&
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
                _preloadService != null &&
                _preloadService.TryConsumeSalespersonDashboard(session?.Username, spId, Period, currentVersion, out var preloaded) &&
                preloaded != null)
            {
                Period.SetAvailableMonths(preloaded.AvailableMonths);
                ApplyOverviewMetrics(preloaded.Overview);

                IsCustomNoData = false;
                CustomEmptyTitle = "No PO / GRN bills";
                CustomEmptySubtitle = "No required PO/GRN bills found in the selected custom range.";

                RefreshSummaryDisplayProperties();
                Documents.ApplyPreloadedData(preloaded.Overview.PendingParties, preloaded.PendingPage1);
                OldDocuments.ApplyPreloadedData(preloaded.Overview.OldPendingParties, preloaded.OldPendingPage1);

                RecordLoadedState(currentVersion, spId, from, to);
                return;
            }

            var availableMonths = await Task.Run(() => _salesService.GetAvailableMonthsAsync(spId));
            Period.SetAvailableMonths(availableMonths);

            if (Period.IsCustomMode && !Period.HasCustomApplied)
            {
                _requiredBillsCount = 0;
                _pendingDeliveredCount = 0;
                _pendingDeliveredAmount = 0;
                _awaitingDeliveryCount = 0;
                _awaitingDeliveryAmount = 0;
                _collectedCount = 0;
                _collectedAmount = 0;
                _oldPendingCount = 0;
                _oldPendingAmount = 0;

                CustomEmptyTitle = "No data";
                CustomEmptySubtitle = "Pick From and To dates above, then tap Apply.";
                IsCustomNoData = true;
                RefreshSummaryDisplayProperties();
                Documents.UpdatePendingPartyChips(Array.Empty<PartyPendingSummary>());
                OldDocuments.UpdatePendingPartyChips(Array.Empty<PartyPendingSummary>());
                await Documents.ReloadAsync();
                if (ShowOldPending)
                    await OldDocuments.ReloadAsync();

                RecordLoadedState(currentVersion, spId, from, to);
                return;
            }

            (from, to) = Period.Range;
            var filter = new SalesFilter
            {
                SalespersonId = spId,
                DateFrom = from,
                DateTo = to
            };

            var overview = await Task.Run(() => _salesService.GetDocumentOverviewAsync(filter));
            ApplyOverviewMetrics(overview);

            IsCustomNoData = Period.IsCustomMode && _requiredBillsCount == 0;
            CustomEmptyTitle = "No PO / GRN bills";
            CustomEmptySubtitle = "No required PO/GRN bills found in the selected custom range.";

            RefreshSummaryDisplayProperties();
            Documents.UpdatePendingPartyChips(overview.PendingParties);
            OldDocuments.UpdatePendingPartyChips(overview.OldPendingParties);
            await Documents.ReloadAsync();
            if (ShowOldPending)
                await OldDocuments.ReloadAsync();

            RecordLoadedState(_salesService.DataVersion, spId, from, to);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to load PO/GRN dashboard: {ex.Message}";
            Logger.Error("Salesperson dashboard error", ex);
        }
        finally
        {
            IsInitialLoading = false;
            IsBusy = false;
        }
    }

    private void ApplyOverviewMetrics(DocumentOverviewSummary overview)
    {
        _requiredBillsCount = overview.RequiredBillsCount;
        _pendingDeliveredCount = overview.PendingDeliveredCount;
        _pendingDeliveredAmount = overview.PendingDeliveredAmount;
        _awaitingDeliveryCount = overview.AwaitingDeliveryCount;
        _awaitingDeliveryAmount = overview.AwaitingDeliveryAmount;
        _collectedCount = overview.BothCollectedCount;
        _collectedAmount = overview.BothCollectedAmount;
        _oldPendingCount = overview.OldPendingCount;
        _oldPendingAmount = overview.OldPendingAmount;
    }

    private void RecordLoadedState(long version, string? salespersonId, DateTime? from, DateTime? to)
    {
        _loadedDataVersion = version;
        _loadedSalespersonId = salespersonId;
        _loadedPeriodMode = Period.Mode;
        _loadedRangeFrom = from;
        _loadedRangeTo = to;
        _loadedCustomApplied = Period.HasCustomApplied;
        _loadedShowOldPending = ShowOldPending;
    }

    private async Task ToggleOldPendingAsync()
    {
        ShowOldPending = !ShowOldPending;
        if (ShowOldPending)
            await OldDocuments.ReloadAsync();
    }

    private async Task OpenAndScrollToOldPendingAsync()
    {
        if (!ShowOldPending)
        {
            ShowOldPending = true;
            await OldDocuments.ReloadAsync();
        }
        ScrollToOldPendingRequested?.Invoke();
    }

    public async Task RefreshDataAsync()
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
        catch (Exception ex)
        {
            ErrorMessage = $"Refresh failed: {ex.Message}";
            Logger.Error("Salesperson refresh error", ex);
        }
        finally
        {
            IsInitialLoading = false;
            IsBusy = false;
        }
    }

    private async Task OpenAnalyticsAsync()
    {
        if (_viewedSalesperson != null)
        {
            await Shell.Current.GoToAsync(AnalyticsViewModel.Route, new Dictionary<string, object>
            {
                [AnalyticsViewModel.SalespersonQueryKey] = _viewedSalesperson
            });
            return;
        }

        await Shell.Current.GoToAsync(AnalyticsViewModel.Route);
    }

    private async Task FilterDocumentsAsync(string? key)
    {
        var filter = key switch
        {
            "AwaitingDelivery" => DocumentCollectionFilter.AwaitingDelivery,
            "Received" => DocumentCollectionFilter.Received,
            "AllRequired" => DocumentCollectionFilter.AllRequired,
            _ => DocumentCollectionFilter.PendingDelivered
        };

        await Documents.SelectFilterAsync(filter);
        ScrollToDocumentsRequested?.Invoke();
    }

    private void RefreshSummaryDisplayProperties()
    {
        OnPropertyChanged(nameof(PendingDeliveredDisplay));
        OnPropertyChanged(nameof(PendingDeliveredCountDisplay));
        OnPropertyChanged(nameof(AwaitingDeliveryDisplay));
        OnPropertyChanged(nameof(AwaitingDeliveryCountDisplay));
        OnPropertyChanged(nameof(CollectedDisplay));
        OnPropertyChanged(nameof(CollectedCountDisplay));
        OnPropertyChanged(nameof(OldPendingDisplay));
        OnPropertyChanged(nameof(OldPendingCountDisplay));
    }
}
