using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using System.Collections.ObjectModel;
using System.Windows.Input;

namespace LedgerAndroid.Src.ViewModels;

/// <summary>
/// Admin Main Dashboard (Priority 1): Overall GRN &amp; PO Received KPIs at top,
/// quick navigation to Priority-2 Analytics and Party PO/GRN Rules, and
/// Other Party GRN / PO Pending collection section at the bottom.
/// </summary>
public class AdminDashboardViewModel : BaseViewModel
{
    private readonly ISalesService _salesService;
    private readonly IAliasService _aliasService;
    private readonly ICloudHubService _cloudHub;
    private readonly IAuthService _authService;
    private readonly ISessionService _sessionService;
    private readonly IReportExportService _reportExport;
    private readonly IDashboardPreloadService? _preloadService;

    private long _loadedDataVersion = -1;
    private string? _loadedSalespersonId;
    private Src.Utility.FilterMode _loadedPeriodMode;
    private DateTime? _loadedRangeFrom;
    private DateTime? _loadedRangeTo;
    private bool _loadedCustomApplied;
    private bool _loadedShowOldPending;

    private Salesperson? _selectedSalesperson;
    private DateTime? _lastUpdated;
    private string _activeWorkbookName = string.Empty;
    private string? _actingAdminUsername;
    private bool _isCustomNoData;
    private bool _isInitialLoading = true;
    private string _customEmptyTitle = "No data";
    private string _customEmptySubtitle = "No matching records in the selected custom range.";
    private string? _exportMessage;
    private string? _exportedFilePath;

    private int _requiredBillsCount;
    private decimal _requiredBillsAmount;
    private int _bothCollectedCount;
    private decimal _bothCollectedAmount;
    private int _grnReceivedCount;
    private decimal _grnReceivedAmount;
    private int _poReceivedCount;
    private decimal _poReceivedAmount;
    private int _pendingDeliveredCount;
    private decimal _pendingDeliveredAmount;
    private int _awaitingDeliveryCount;
    private decimal _awaitingDeliveryAmount;
    private int _oldPendingCount;
    private decimal _oldPendingAmount;
    private bool _showOldPending;

    public event Action? ScrollToPendingRequested;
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

    public ObservableRangeCollection<Salesperson> Salespeople { get; } = new();
    public PeriodSelector Period { get; } = new();
    public DocumentTrackingList Documents { get; }
    public DocumentTrackingList OldDocuments { get; }

    public Salesperson? SelectedSalesperson
    {
        get => _selectedSalesperson;
        set
        {
            if (SetProperty(ref _selectedSalesperson, value))
            {
                OnPropertyChanged(nameof(HasSalespersonFilter));
                _ = LoadDataAsync();
            }
        }
    }

    public bool HasSalespersonFilter => _selectedSalesperson != null;

    public DateTime? LastUpdated
    {
        get => _lastUpdated;
        set => SetProperty(ref _lastUpdated, value);
    }

    public string RefreshButtonText => IsBusy ? "Refreshing..." : "Refresh";

    public string WorkbookSourceCaption => string.IsNullOrWhiteSpace(_activeWorkbookName)
        ? (_cloudHub.IsConfigured ? "Source: Google Drive Hub" : "Source: Bundled register (Oct-2026)")
        : (_cloudHub.IsConfigured ? $"Google Drive: {_activeWorkbookName}" : $"Uploaded: {_activeWorkbookName}");

    public string BothCollectedDisplay => Period.IsCustomMode && _requiredBillsCount == 0 ? "No data" : CurrencyFormatter.Format(_bothCollectedAmount);
    public string BothCollectedCountDisplay => Period.IsCustomMode && _requiredBillsCount == 0
        ? "No matching bills"
        : $"{_bothCollectedCount:N0} of {_requiredBillsCount:N0} required bills complete";

    public string GrnReceivedDisplay => Period.IsCustomMode && _grnReceivedCount == 0 ? "No data" : CurrencyFormatter.Format(_grnReceivedAmount);
    public string GrnReceivedCountDisplay => $"{_grnReceivedCount:N0} bills received";

    public string PoReceivedDisplay => Period.IsCustomMode && _poReceivedCount == 0 ? "No data" : CurrencyFormatter.Format(_poReceivedAmount);
    public string PoReceivedCountDisplay => $"{_poReceivedCount:N0} POs received";

    public string PendingDeliveredDisplay => Period.IsCustomMode && _pendingDeliveredCount == 0 ? "₹0" : CurrencyFormatter.Format(_pendingDeliveredAmount);
    public string PendingDeliveredCountDisplay => $"{_pendingDeliveredCount:N0} delivered pending (≤ 1 mo)";

    public string AwaitingDeliveryDisplay => Period.IsCustomMode && _awaitingDeliveryCount == 0 ? "₹0" : CurrencyFormatter.Format(_awaitingDeliveryAmount);
    public string AwaitingDeliveryCountDisplay => $"{_awaitingDeliveryCount:N0} awaiting delivery (≤ 1 mo)";

    public string OldPendingDisplay => Period.IsCustomMode && _oldPendingCount == 0 ? "₹0" : CurrencyFormatter.Format(_oldPendingAmount);
    public string OldPendingCountDisplay => $"{_oldPendingCount:N0} bills older than 1 month still pending";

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

    public ICommand ManualRefreshCommand { get; }
    public ICommand OpenAnalyticsCommand { get; }
    public ICommand OpenPartyRulesCommand { get; }
    public ICommand OpenUploadExcelCommand { get; }
    public ICommand ExportExcelReportCommand { get; }
    public ICommand OpenExportedReportCommand { get; }
    public ICommand DismissExportMessageCommand { get; }
    public ICommand FilterPendingSectionCommand { get; }
    public ICommand ScrollToOldPendingCommand { get; }
    public ICommand ToggleOldPendingCommand { get; }
    public ICommand ClearSalespersonFilterCommand { get; }

    public AdminDashboardViewModel(
        ISalesService salesService,
        IAliasService aliasService,
        ICloudHubService cloudHub,
        IAuthService authService,
        ISessionService sessionService,
        IReportExportService reportExport,
        IDashboardPreloadService? preloadService = null)
    {
        _salesService = salesService;
        _aliasService = aliasService;
        _cloudHub = cloudHub;
        _authService = authService;
        _sessionService = sessionService;
        _reportExport = reportExport;
        _preloadService = preloadService;
        _activeWorkbookName = Preferences.Default.Get(Constants.UploadedWorkbookNamePrefKey, string.Empty);

        ManualRefreshCommand = new Command(async () => await RefreshDataAsync());
        OpenAnalyticsCommand = new Command(async () => await Shell.Current.GoToAsync(AnalyticsViewModel.Route));
        OpenPartyRulesCommand = new Command(async () => await Shell.Current.GoToAsync(PartyRulesViewModel.Route));
        OpenUploadExcelCommand = new Command(async () => await Shell.Current.GoToAsync(UploadExcelViewModel.Route));
        ExportExcelReportCommand = new Command(async () => await ExportExcelReportAsync());
        OpenExportedReportCommand = new Command(async () => await OpenExportedReportAsync());
        DismissExportMessageCommand = new Command(() =>
        {
            ExportMessage = null;
            ExportedFilePath = null;
        });
        FilterPendingSectionCommand = new Command<string>(async key => await FilterPendingSectionAsync(key));
        ScrollToOldPendingCommand = new Command(async () => await OpenAndScrollToOldPendingAsync());
        ToggleOldPendingCommand = new Command(async () => await ToggleOldPendingAsync());
        ClearSalespersonFilterCommand = new Command(() => SelectedSalesperson = null);

        Documents = new DocumentTrackingList(
            _salesService,
            () => Period.Range,
            () => SelectedSalesperson?.Id,
            () => true,
            () => _actingAdminUsername,
            onDataMutatedAsync: () => LoadDataAsync(forceReload: true),
            isUnappliedCustomProvider: () => Period.IsCustomMode && !Period.HasCustomApplied,
            sectionTitle: "Other Party GRN / PO Pending",
            initialFilter: DocumentCollectionFilter.PendingDelivered);

        OldDocuments = new DocumentTrackingList(
            _salesService,
            () => Period.Range,
            () => SelectedSalesperson?.Id,
            () => true,
            () => _actingAdminUsername,
            onDataMutatedAsync: () => LoadDataAsync(forceReload: true),
            isUnappliedCustomProvider: () => Period.IsCustomMode && !Period.HasCustomApplied,
            sectionTitle: "Old GRN / PO Pending (> 1 Month)",
            initialFilter: DocumentCollectionFilter.AllUncollected,
            olderThanOneMonthFilter: true,
            showStatusPills: false,
            emptyMessage: "No GRN / PO bills older than 1 month pending.");

        Period.Changed += () => _ = LoadDataAsync();
        LoadSalespeople();
    }

    private void LoadSalespeople()
    {
        Salespeople.ReplaceRange(_aliasService.GetAllSalespeople());
    }

    public async Task LoadDataAsync(bool forceReload = false)
    {
        _activeWorkbookName = Preferences.Default.Get(Constants.UploadedWorkbookNamePrefKey, string.Empty);
        OnPropertyChanged(nameof(WorkbookSourceCaption));

        var (from, to) = Period.Range;
        var currentVersion = _salesService.DataVersion;
        var currentSp = SelectedSalesperson?.Id;

        if (!forceReload &&
            _loadedDataVersion == currentVersion &&
            string.Equals(_loadedSalespersonId, currentSp, StringComparison.OrdinalIgnoreCase) &&
            _loadedPeriodMode == Period.Mode &&
            _loadedRangeFrom == from &&
            _loadedRangeTo == to &&
            _loadedCustomApplied == Period.HasCustomApplied)
        {
            IsInitialLoading = false;
            return;
        }

        IsBusy = true;
        ErrorMessage = null;

        try
        {
            var session = await _sessionService.RestoreSessionAsync();
            _actingAdminUsername = session?.Username;

            if (!forceReload &&
                _preloadService != null &&
                _preloadService.TryConsumeAdminDashboard(session?.Username, currentSp, Period, currentVersion, out var preloaded) &&
                preloaded != null)
            {
                Period.SetAvailableMonths(preloaded.AvailableMonths);
                ApplyOverviewMetrics(preloaded.Overview);
                SyncSalespeopleFromSummaries(preloaded.SalespersonSummaries);

                if (preloaded.LastSyncedUtc.HasValue)
                    LastUpdated = preloaded.LastSyncedUtc.Value.ToLocalTime();

                IsCustomNoData = false;
                CustomEmptyTitle = "No PO / GRN bills";
                CustomEmptySubtitle = "No required PO/GRN bills found in the selected custom range.";

                RefreshSummaryDisplayProperties();
                Documents.ApplyPreloadedData(preloaded.Overview.PendingParties, preloaded.PendingPage1);
                OldDocuments.ApplyPreloadedData(preloaded.Overview.OldPendingParties, preloaded.OldPendingPage1);

                RecordLoadedState(currentVersion, currentSp, from, to);
                return;
            }

            var availableMonths = await Task.Run(() => _salesService.GetAvailableMonthsAsync());
            Period.SetAvailableMonths(availableMonths);

            if (Period.IsCustomMode && !Period.HasCustomApplied)
            {
                _requiredBillsCount = 0;
                _requiredBillsAmount = 0;
                _bothCollectedCount = 0;
                _bothCollectedAmount = 0;
                _grnReceivedCount = 0;
                _grnReceivedAmount = 0;
                _poReceivedCount = 0;
                _poReceivedAmount = 0;
                _pendingDeliveredCount = 0;
                _pendingDeliveredAmount = 0;
                _awaitingDeliveryCount = 0;
                _awaitingDeliveryAmount = 0;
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

                RecordLoadedState(currentVersion, currentSp, from, to);
                return;
            }

            (from, to) = Period.Range;
            var filter = new SalesFilter
            {
                DateFrom = from,
                DateTo = to,
                SalespersonId = currentSp
            };

            var overviewTask = Task.Run(() => _salesService.GetDocumentOverviewAsync(filter));
            var summariesTask = Task.Run(() => _salesService.GetSalespersonSummariesAsync(new SalesFilter { DateFrom = from, DateTo = to }));
            await Task.WhenAll(overviewTask, summariesTask);

            var docOverview = await overviewTask;
            var summaries = await summariesTask;

            ApplyOverviewMetrics(docOverview);
            SyncSalespeopleFromSummaries(summaries);

            IsCustomNoData = Period.IsCustomMode && _requiredBillsCount == 0;
            CustomEmptyTitle = "No PO / GRN bills";
            CustomEmptySubtitle = "No required PO/GRN bills found in the selected custom range.";

            RefreshSummaryDisplayProperties();
            Documents.UpdatePendingPartyChips(docOverview.PendingParties);
            OldDocuments.UpdatePendingPartyChips(docOverview.OldPendingParties);
            await Documents.ReloadAsync();
            if (ShowOldPending)
                await OldDocuments.ReloadAsync();

            RecordLoadedState(_salesService.DataVersion, currentSp, from, to);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to load admin overview: {ex.Message}";
            Logger.Error("Admin overview error", ex);
        }
        finally
        {
            IsInitialLoading = false;
            IsBusy = false;
        }
    }

    private void ApplyOverviewMetrics(DocumentOverviewSummary docOverview)
    {
        _requiredBillsCount = docOverview.RequiredBillsCount;
        _requiredBillsAmount = docOverview.RequiredBillsAmount;
        _bothCollectedCount = docOverview.BothCollectedCount;
        _bothCollectedAmount = docOverview.BothCollectedAmount;
        _grnReceivedCount = docOverview.GrnReceivedCount;
        _grnReceivedAmount = docOverview.GrnReceivedAmount;
        _poReceivedCount = docOverview.PoReceivedCount;
        _poReceivedAmount = docOverview.PoReceivedAmount;
        _pendingDeliveredCount = docOverview.PendingDeliveredCount;
        _pendingDeliveredAmount = docOverview.PendingDeliveredAmount;
        _awaitingDeliveryCount = docOverview.AwaitingDeliveryCount;
        _awaitingDeliveryAmount = docOverview.AwaitingDeliveryAmount;
        _oldPendingCount = docOverview.OldPendingCount;
        _oldPendingAmount = docOverview.OldPendingAmount;
    }

    private void SyncSalespeopleFromSummaries(IReadOnlyList<SalespersonSummaryCard> summaries)
    {
        var existingIds = new HashSet<string>(Salespeople.Select(s => s.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var card in summaries)
        {
            var normalizedId = Utility.IdGenerator.NormalizeSalespersonId(card.Id);
            if (string.IsNullOrEmpty(normalizedId))
                continue;

            if (_aliasService.GetSalespersonById(normalizedId) == null)
            {
                _aliasService.AddSalesperson(new Salesperson
                {
                    Id = normalizedId,
                    DisplayName = string.IsNullOrWhiteSpace(card.DisplayName) ? normalizedId : card.DisplayName
                });
            }

            if (!existingIds.Contains(normalizedId))
            {
                Salespeople.Add(new Salesperson
                {
                    Id = normalizedId,
                    DisplayName = card.DisplayName
                });
                existingIds.Add(normalizedId);
            }
        }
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
            {
                LastUpdated = result.RefreshedAt;
                await LoadDataAsync(forceReload: true);
                await _authService.EnsureSalespersonAccountsAsync(_aliasService.GetAllSalespeople());
            }
            else
            {
                ErrorMessage = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Refresh failed: {ex.Message}";
            Logger.Error("Admin refresh error", ex);
        }
        finally
        {
            IsInitialLoading = false;
            IsBusy = false;
        }
    }

    private async Task FilterPendingSectionAsync(string? key)
    {
        var filter = key switch
        {
            "Received" => DocumentCollectionFilter.Received,
            "AwaitingDelivery" => DocumentCollectionFilter.AwaitingDelivery,
            "All" => DocumentCollectionFilter.AllRequired,
            _ => DocumentCollectionFilter.PendingDelivered
        };

        await Documents.SelectFilterAsync(filter);
        ScrollToPendingRequested?.Invoke();
    }

    private async Task ExportExcelReportAsync()
    {
        if (IsBusy)
            return;

        ErrorMessage = null;
        ExportMessage = null;
        ExportedFilePath = null;

        try
        {
            var (from, to) = Period.Range;
            var bounds = await _salesService.GetLedgerDateBoundsAsync(SelectedSalesperson?.Id);
            var options = await Src.Views.ExportReportModalPage.PromptAsync(
                from,
                to,
                bounds,
                SelectedSalesperson?.DisplayWithId);

            if (options == null)
                return;

            IsBusy = true;
            var exportResult = await Src.Views.ExportReportModalPage.ExecuteExportAsync(
                _salesService,
                _reportExport,
                options,
                SelectedSalesperson?.Id,
                SelectedSalesperson?.DisplayWithId);

            if (!exportResult.Success)
            {
                ErrorMessage = exportResult.ErrorMessage;
                return;
            }

            ExportedFilePath = exportResult.FilePath;
            ExportMessage = exportResult.Message;

#if !WINDOWS
            if (!string.IsNullOrWhiteSpace(exportResult.FilePath))
                await _reportExport.OpenOrShareFileAsync(exportResult.FilePath);
#endif
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to export Excel report: {ex.Message}";
            Logger.Error("ExportExcelReportAsync failed", ex);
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
        OnPropertyChanged(nameof(BothCollectedDisplay));
        OnPropertyChanged(nameof(BothCollectedCountDisplay));
        OnPropertyChanged(nameof(GrnReceivedDisplay));
        OnPropertyChanged(nameof(GrnReceivedCountDisplay));
        OnPropertyChanged(nameof(PoReceivedDisplay));
        OnPropertyChanged(nameof(PoReceivedCountDisplay));
        OnPropertyChanged(nameof(PendingDeliveredDisplay));
        OnPropertyChanged(nameof(PendingDeliveredCountDisplay));
        OnPropertyChanged(nameof(AwaitingDeliveryDisplay));
        OnPropertyChanged(nameof(AwaitingDeliveryCountDisplay));
        OnPropertyChanged(nameof(OldPendingDisplay));
        OnPropertyChanged(nameof(OldPendingCountDisplay));
    }
}
