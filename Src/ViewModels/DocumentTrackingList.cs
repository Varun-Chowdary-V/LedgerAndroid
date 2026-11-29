using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.Views;

namespace LedgerAndroid.Src.ViewModels;

public sealed record DocumentTrackingRow(
    SaleDocumentTrackingItem SourceItem,
    string BillTitle,
    string PartyLine,
    string SalespersonLocationLine,
    string RequirementLabel,
    string DeliveryLabel,
    string StateLabel,
    string ExistingDocsLine,
    string AmountDisplay,
    string CollectButtonLabel,
    bool IsCollected,
    bool IsDelivered,
    bool IsPoAndGrn,
    bool ShowAdminRuleButton,
    bool IsOlderThanOneMonth,
    string AgeBadgeText);

public sealed record PartyChipRow(
    string? GroupKey,
    string DisplayName,
    string Label,
    bool IsSelected);

/// <summary>
/// Shared paginated PO/GRN tracking list used on both the Admin Main Dashboard
/// ("Other Party GRN / PO Pending") and the Salesperson Main Dashboard ("PO &amp; GRN Collection").
/// </summary>
public sealed class DocumentTrackingList : INotifyPropertyChanged
{
    private const int PageSize = 10;

    private readonly ISalesService _salesService;
    private readonly Func<(DateTime? From, DateTime? To)> _rangeProvider;
    private readonly Func<string?> _salespersonIdProvider;
    private readonly Func<bool>? _isUnappliedCustomProvider;
    private readonly Func<bool> _isAdminModeProvider;
    private readonly Func<string?> _actingUsernameProvider;
    private readonly Func<Task>? _onDataMutatedAsync;
    private readonly bool? _olderThanOneMonthFilter;
    private readonly bool _showStatusPills;
    private readonly string _emptyMessage;

    private DocumentCollectionFilter _filter = DocumentCollectionFilter.PendingDelivered;
    private string? _selectedPartyGroupKey;
    private string? _selectedPartyDisplayName;
    private List<PartyPendingSummary> _latestPendingParties = new();
    private string _sectionTitle = "PO & GRN Pending";
    private string _searchText = string.Empty;
    private string _summary = string.Empty;
    private string? _statusMessage;
    private string? _errorMessage;
    private int _page = 1;
    private int _totalCount;
    private int _version;
    private bool _isLoading;
    private bool _hasMore;
    private CancellationTokenSource? _searchDebounceCts;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableRangeCollection<DocumentTrackingRow> Items { get; } = new();
    public ObservableRangeCollection<PartyChipRow> PartyChips { get; } = new();

    public ICommand SelectFilterCommand { get; }
    public ICommand SelectPartyChipCommand { get; }
    public ICommand OpenPartyDataEntryCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand LoadMoreCommand { get; }
    public ICommand CollectDocumentsCommand { get; }
    public ICommand ConfigureRuleCommand { get; }
    public ICommand OpenDetailCommand { get; }

    public DocumentTrackingList(
        ISalesService salesService,
        Func<(DateTime? From, DateTime? To)> rangeProvider,
        Func<string?> salespersonIdProvider,
        Func<bool> isAdminModeProvider,
        Func<string?> actingUsernameProvider,
        Func<Task>? onDataMutatedAsync = null,
        Func<bool>? isUnappliedCustomProvider = null,
        string sectionTitle = "PO & GRN Pending",
        DocumentCollectionFilter initialFilter = DocumentCollectionFilter.PendingDelivered,
        bool? olderThanOneMonthFilter = null,
        bool showStatusPills = true,
        string emptyMessage = "No bills match this filter.")
    {
        _salesService = salesService;
        _rangeProvider = rangeProvider;
        _salespersonIdProvider = salespersonIdProvider;
        _isAdminModeProvider = isAdminModeProvider;
        _actingUsernameProvider = actingUsernameProvider;
        _onDataMutatedAsync = onDataMutatedAsync;
        _isUnappliedCustomProvider = isUnappliedCustomProvider;
        _sectionTitle = sectionTitle;
        _filter = initialFilter;
        _olderThanOneMonthFilter = olderThanOneMonthFilter;
        _showStatusPills = showStatusPills;
        _emptyMessage = emptyMessage;

        SelectFilterCommand = new Command<string>(async key =>
        {
            var next = key switch
            {
                "AwaitingDelivery" => DocumentCollectionFilter.AwaitingDelivery,
                "Received" => DocumentCollectionFilter.Received,
                "AllRequired" => DocumentCollectionFilter.AllRequired,
                "AllUncollected" => DocumentCollectionFilter.AllUncollected,
                _ => DocumentCollectionFilter.PendingDelivered
            };
            await SelectFilterAsync(next);
        });

        SelectPartyChipCommand = new Command<PartyChipRow>(async chip =>
        {
            if (chip == null) return;
            _selectedPartyGroupKey = chip.GroupKey;
            _selectedPartyDisplayName = string.IsNullOrWhiteSpace(chip.GroupKey) ? null : chip.DisplayName;
            OnPropertyChanged(nameof(HasSelectedParty));
            OnPropertyChanged(nameof(SelectedPartyActionText));
            RebuildPartyChips();
            await ReloadAsync();
        });

        OpenPartyDataEntryCommand = new Command(async () => await OpenPartyDataEntryAsync());
        ClearSearchCommand = new Command(() => SearchText = string.Empty);
        LoadMoreCommand = new Command(async () => await LoadMoreAsync());
        CollectDocumentsCommand = new Command<DocumentTrackingRow>(async row => await OpenCollectModalAsync(row));
        ConfigureRuleCommand = new Command<DocumentTrackingRow>(async row => await ConfigureRuleAsync(row));
        OpenDetailCommand = new Command<DocumentTrackingRow>(async row => await OpenDetailAsync(row));
    }

    public bool ShowStatusPills => _showStatusPills;
    public string EmptyMessage => _emptyMessage;
    public bool HasSelectedParty => !string.IsNullOrWhiteSpace(_selectedPartyGroupKey);
    public string SelectedPartyActionText => string.IsNullOrWhiteSpace(_selectedPartyDisplayName)
        ? "Enter PO / GRN for Party ›"
        : $"Enter PO / GRN for {_selectedPartyDisplayName} ›";

    public string SectionTitle
    {
        get => _sectionTitle;
        set { _sectionTitle = value; OnPropertyChanged(); }
    }

    public bool IsPendingFilter => _filter == DocumentCollectionFilter.PendingDelivered;
    public bool IsAwaitingFilter => _filter == DocumentCollectionFilter.AwaitingDelivery;
    public bool IsReceivedFilter => _filter == DocumentCollectionFilter.Received;
    public bool IsAllRequiredFilter => _filter == DocumentCollectionFilter.AllRequired;

    public string SearchText
    {
        get => _searchText;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_searchText, next, StringComparison.Ordinal))
                return;

            _searchText = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSearchText));
            ScheduleSearchReload();
        }
    }

    public bool HasSearchText => !string.IsNullOrWhiteSpace(_searchText);
    public bool HasPartyChips => PartyChips.Count > 1;
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            _isLoading = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLoadingInitial));
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    public bool IsLoadingInitial => _isLoading && _page == 1;
    public bool HasMore
    {
        get => _hasMore;
        private set { _hasMore = value; OnPropertyChanged(); OnPropertyChanged(nameof(LoadMoreButtonText)); }
    }

    public string LoadMoreButtonText
    {
        get
        {
            var remaining = Math.Max(0, _totalCount - Items.Count);
            if (remaining <= 0) return "Load More";
            return $"Load More (next {Math.Min(PageSize, remaining)} of {remaining:N0} remaining)";
        }
    }

    public string Summary
    {
        get => _summary;
        private set { _summary = value; OnPropertyChanged(); }
    }

    public string? StatusMessage
    {
        get => _statusMessage;
        private set { _statusMessage = value; OnPropertyChanged(); }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set { _errorMessage = value; OnPropertyChanged(); }
    }

    public bool IsEmpty => !IsLoading && Items.Count == 0;

    public void UpdatePendingPartyChips(IEnumerable<PartyPendingSummary> pendingParties)
    {
        _latestPendingParties = pendingParties?.ToList() ?? new List<PartyPendingSummary>();
        if (!string.IsNullOrWhiteSpace(_selectedPartyGroupKey) &&
            !_latestPendingParties.Any(p => p.GroupKey.Equals(_selectedPartyGroupKey, StringComparison.OrdinalIgnoreCase)))
        {
            _selectedPartyGroupKey = null;
        }
        RebuildPartyChips();
    }

    public async Task SelectFilterAsync(DocumentCollectionFilter filter)
    {
        if (_filter == filter && Items.Count > 0)
            return;

        _filter = filter;
        OnPropertyChanged(nameof(IsPendingFilter));
        OnPropertyChanged(nameof(IsAwaitingFilter));
        OnPropertyChanged(nameof(IsReceivedFilter));
        OnPropertyChanged(nameof(IsAllRequiredFilter));
        await ReloadAsync();
    }

    public void SelectPartyFilter(string? groupKey)
    {
        _selectedPartyGroupKey = string.IsNullOrWhiteSpace(groupKey) ? null : groupKey.Trim();
        RebuildPartyChips();
        _ = ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        _page = 1;
        await FetchPageAsync(append: false);
    }

    public void ApplyPreloadedData(IEnumerable<PartyPendingSummary> pendingParties, PagedResult<SaleDocumentTrackingItem> page)
    {
        _version++;
        _page = 1;
        IsLoading = false;
        ErrorMessage = null;
        UpdatePendingPartyChips(pendingParties);

        var isAdminMode = _isAdminModeProvider();
        var rows = new List<DocumentTrackingRow>(page.Items.Count);
        foreach (var item in page.Items)
            rows.Add(ToRow(item, isAdminMode));
        Items.ReplaceRange(rows);

        _totalCount = page.TotalCount;
        HasMore = page.HasNextPage;
        Summary = page.TotalCount == 0
            ? "No matching bills"
            : $"Showing {Items.Count:N0} of {page.TotalCount:N0} bills";
        OnPropertyChanged(nameof(LoadMoreButtonText));
        OnPropertyChanged(nameof(IsEmpty));
    }

    public async Task LoadMoreAsync()
    {
        if (IsLoading || !HasMore)
            return;

        _page++;
        await FetchPageAsync(append: true);
    }

    private void RebuildPartyChips()
    {
        var chips = new List<PartyChipRow>(Math.Min(13, _latestPendingParties.Count + 1))
        {
            new PartyChipRow(null, "All Parties", "All Parties", string.IsNullOrWhiteSpace(_selectedPartyGroupKey))
        };
        foreach (var p in _latestPendingParties.Take(12))
        {
            var selected = !string.IsNullOrWhiteSpace(_selectedPartyGroupKey) &&
                           p.GroupKey.Equals(_selectedPartyGroupKey, StringComparison.OrdinalIgnoreCase);
            chips.Add(new PartyChipRow(p.GroupKey, p.DisplayName, $"{p.DisplayName} ({p.PendingCount})", selected));
        }
        PartyChips.ReplaceRange(chips);
        OnPropertyChanged(nameof(HasPartyChips));
    }

    private void ScheduleSearchReload()
    {
        _searchDebounceCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchDebounceCts = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(250, cts.Token);
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    if (!cts.IsCancellationRequested)
                        await ReloadAsync();
                });
            }
            catch (TaskCanceledException)
            {
                // Superseded by newer typing.
            }
        });
    }

    private async Task FetchPageAsync(bool append)
    {
        var requestVersion = ++_version;
        IsLoading = true;
        ErrorMessage = null;

        try
        {
            if (_isUnappliedCustomProvider?.Invoke() == true)
            {
                Items.Clear();
                _totalCount = 0;
                HasMore = false;
                Summary = "Pick dates above and tap Apply";
                return;
            }

            var (from, to) = _rangeProvider();
            var filter = new SalesFilter
            {
                SearchText = string.IsNullOrWhiteSpace(_searchText) ? null : _searchText.Trim(),
                DateFrom = from,
                DateTo = to,
                SalespersonId = _salespersonIdProvider(),
                Page = _page,
                PageSize = PageSize
            };

            var page = await _salesService.GetDocumentTrackingItemsAsync(
                filter,
                _selectedPartyGroupKey,
                _filter,
                _olderThanOneMonthFilter);
            if (requestVersion != _version)
                return;

            var isAdminMode = _isAdminModeProvider();
            var rows = new List<DocumentTrackingRow>(page.Items.Count);
            foreach (var item in page.Items)
                rows.Add(ToRow(item, isAdminMode));

            if (append)
                Items.AddRange(rows);
            else
                Items.ReplaceRange(rows);

            _totalCount = page.TotalCount;
            HasMore = page.HasNextPage;
            Summary = page.TotalCount == 0
                ? "No matching bills"
                : $"Showing {Items.Count:N0} of {page.TotalCount:N0} bills";
            OnPropertyChanged(nameof(LoadMoreButtonText));
        }
        catch (Exception ex)
        {
            if (requestVersion != _version)
                return;

            ErrorMessage = $"Failed to load PO/GRN bills: {ex.Message}";
            Logger.Error("DocumentTrackingList load failed", ex);
        }
        finally
        {
            if (requestVersion == _version)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    private static DocumentTrackingRow ToRow(SaleDocumentTrackingItem item, bool isAdminMode)
    {
        var s = item.SaleItem;
        var poPart = string.IsNullOrWhiteSpace(s.PoNumber) ? "PO: —" : $"PO: {s.PoNumber}";
        var grnPart = string.IsNullOrWhiteSpace(s.GrnNumber) ? "GRN: —" : $"GRN: {s.GrnNumber}";
        var docsLine = item.RequirementMode == DocumentRequirementMode.PoAndGrnRequired
            ? $"{poPart} · {grnPart}"
            : grnPart;

        var collectLabel = item.IsCollected
            ? "Edit PO / GRN"
            : (item.IsDelivered
                ? (item.RequirementMode == DocumentRequirementMode.PoAndGrnRequired ? "Collect PO / GRN" : "Collect GRN")
                : "Deliver & Collect");

        var ageBadge = item.IsOlderThanOneMonth
            ? $"{item.AgeDays}d (> 1 mo)"
            : $"{item.AgeDays}d";

        return new DocumentTrackingRow(
            item,
            $"Bill #{s.BillRefNo} · {s.BillDate:dd MMM yyyy}",
            s.PartyName,
            $"{item.LocationDisplay} · {item.SalespersonDisplay}",
            item.RequirementLabel,
            item.IsDelivered ? "Delivered" : "Not Delivered",
            item.CollectionStateLabel,
            docsLine,
            CurrencyFormatter.Format(s.NetSales),
            collectLabel,
            item.IsCollected,
            item.IsDelivered,
            item.RequirementMode == DocumentRequirementMode.PoAndGrnRequired,
            ShowAdminRuleButton: isAdminMode,
            IsOlderThanOneMonth: item.IsOlderThanOneMonth,
            AgeBadgeText: ageBadge);
    }

    private async Task OpenPartyDataEntryAsync()
    {
        if (Shell.Current == null || string.IsNullOrWhiteSpace(_selectedPartyGroupKey))
            return;

        await Shell.Current.GoToAsync("DataEntryPage", new Dictionary<string, object>
        {
            [DataEntryViewModel.InitialTabQueryKey] = DataEntryViewModel.PoGrnTabIndex,
            [DataEntryViewModel.InitialPartyNameQueryKey] = _selectedPartyDisplayName ?? _selectedPartyGroupKey
        });
    }

    private async Task OpenCollectModalAsync(DocumentTrackingRow? row)
    {
        if (row == null || Shell.Current == null)
            return;

        StatusMessage = null;
        ErrorMessage = null;

        var modal = new CollectDocumentModalPage(_salesService, row.SourceItem);
        await Shell.Current.Navigation.PushModalAsync(modal);
        var result = await modal.ResultTask;

        if (result is { Success: true })
        {
            StatusMessage = result.Message;
            if (_onDataMutatedAsync != null)
                await _onDataMutatedAsync();
            else
                await ReloadAsync();
        }
    }

    private async Task ConfigureRuleAsync(DocumentTrackingRow? row)
    {
        if (row == null || !_isAdminModeProvider())
            return;

        StatusMessage = null;
        ErrorMessage = null;

        var result = await AdminRulePromptHelper.PromptAndApplyRuleAsync(
            _salesService,
            row.SourceItem,
            _actingUsernameProvider());

        if (result == null)
            return;

        if (!result.Success)
        {
            ErrorMessage = result.ErrorMessage;
            return;
        }

        StatusMessage = result.Message;
        if (_onDataMutatedAsync != null)
            await _onDataMutatedAsync();
        else
            await ReloadAsync();
    }

    private static async Task OpenDetailAsync(DocumentTrackingRow? row)
    {
        if (row == null || Shell.Current == null)
            return;

        var s = row.SourceItem.SaleItem;
        var txRow = new TransactionRow(
            $"{s.BillRefNo} · {s.PartyName}",
            $"{s.BillDate:dd MMM yyyy} · {s.SalespersonId} · {s.PaymentStatusSummary}",
            row.ExistingDocsLine,
            CurrencyFormatter.Format(s.NetSales),
            SaleItem: s);

        await Shell.Current.GoToAsync(TransactionDetailViewModel.Route, new Dictionary<string, object>
        {
            [TransactionDetailViewModel.RowQueryKey] = txRow
        });
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
