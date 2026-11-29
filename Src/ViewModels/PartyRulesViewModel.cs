using System.Collections.ObjectModel;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.ViewModels;

public sealed record PartyGroupRuleRow(
    string GroupKey,
    string DisplayName,
    DocumentRequirementMode ActiveMode,
    bool IsExplicitRule,
    int TotalBillsCount,
    int BranchCount,
    string MetaLine)
{
    public string ModeLabel => ActiveMode.ToDisplayLabel();
    public bool IsPoAndGrn => ActiveMode == DocumentRequirementMode.PoAndGrnRequired;
    public bool IsGrnOnly => ActiveMode == DocumentRequirementMode.GrnOnlyRequired;
    public bool IsNotRequired => ActiveMode == DocumentRequirementMode.NotRequired;
}

public sealed record OverrideRuleRow(
    string Key,
    string Title,
    string Subtitle,
    DocumentRequirementMode Mode,
    bool IsLocationOverride)
{
    public string ModeLabel => Mode.ToDisplayLabel();
}

public sealed class PartyRulesViewModel : BaseViewModel
{
    public const string Route = "PartyRulesPage";

    private const int UnsearchedPageIncrement = 20;

    private readonly ISalesService _salesService;
    private readonly ISessionService _sessionService;
    private readonly IAuthService _authService;
    private readonly List<PartyGroupRuleRow> _allGroups = new();

    private bool _hasLoaded;
    private long _loadedDataVersion = -1;
    private string _loadedAdminKey = string.Empty;
    private int _visibleUnsearchedLimit = UnsearchedPageIncrement;
    private bool _hasMoreGroups;
    private int _remainingGroupsCount;
    private bool _isAuthorizedAdmin;
    private string? _actingAdminUsername;
    private string _searchQuery = string.Empty;
    private DocumentRequirementMode? _defaultOtherPartiesMode;
    private string? _successMessage;
    private string? _statusErrorMessage;

    public ObservableRangeCollection<PartyGroupRuleRow> Groups { get; } = new();
    public ObservableRangeCollection<OverrideRuleRow> Overrides { get; } = new();

    public bool HasMoreGroups
    {
        get => _hasMoreGroups;
        private set => SetProperty(ref _hasMoreGroups, value);
    }

    public string LoadMoreGroupsText => _remainingGroupsCount > 0
        ? $"Show More Party Chains ({_remainingGroupsCount} remaining)"
        : "Show More Party Chains";

    public bool IsAuthorizedAdmin
    {
        get => _isAuthorizedAdmin;
        private set => SetProperty(ref _isAuthorizedAdmin, value);
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                OnPropertyChanged(nameof(HasSearchQuery));
                ApplyFilter();
            }
        }
    }

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);

    public bool IsOtherExcel => !_defaultOtherPartiesMode.HasValue;
    public bool IsOtherGrnOnly => _defaultOtherPartiesMode == DocumentRequirementMode.GrnOnlyRequired;
    public bool IsOtherPoGrn => _defaultOtherPartiesMode == DocumentRequirementMode.PoAndGrnRequired;
    public bool IsOtherNotRequired => _defaultOtherPartiesMode == DocumentRequirementMode.NotRequired;

    public bool HasOverrides => Overrides.Count > 0;

    public string? SuccessMessage
    {
        get => _successMessage;
        private set => SetProperty(ref _successMessage, value);
    }

    public string? StatusErrorMessage
    {
        get => _statusErrorMessage;
        private set => SetProperty(ref _statusErrorMessage, value);
    }

    public ICommand SetDefaultOtherCommand { get; }
    public ICommand SetGroupPoGrnCommand { get; }
    public ICommand SetGroupGrnOnlyCommand { get; }
    public ICommand SetGroupNotNeededCommand { get; }
    public ICommand RemoveOverrideCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand DismissStatusCommand { get; }
    public ICommand LoadMoreGroupsCommand { get; }
    public ICommand GoBackCommand { get; }

    public PartyRulesViewModel(
        ISalesService salesService,
        ISessionService sessionService,
        IAuthService authService)
    {
        _salesService = salesService;
        _sessionService = sessionService;
        _authService = authService;

        SetDefaultOtherCommand = new Command<string>(async key => await SetDefaultOtherAsync(key));
        SetGroupPoGrnCommand = new Command<PartyGroupRuleRow>(async row => await SetGroupModeAsync(row, DocumentRequirementMode.PoAndGrnRequired));
        SetGroupGrnOnlyCommand = new Command<PartyGroupRuleRow>(async row => await SetGroupModeAsync(row, DocumentRequirementMode.GrnOnlyRequired));
        SetGroupNotNeededCommand = new Command<PartyGroupRuleRow>(async row => await SetGroupModeAsync(row, DocumentRequirementMode.NotRequired));
        RemoveOverrideCommand = new Command<OverrideRuleRow>(async ov => await RemoveOverrideAsync(ov));
        ClearSearchCommand = new Command(() => SearchQuery = string.Empty);
        DismissStatusCommand = new Command(() =>
        {
            SuccessMessage = null;
            StatusErrorMessage = null;
        });
        LoadMoreGroupsCommand = new Command(() =>
        {
            _visibleUnsearchedLimit += UnsearchedPageIncrement;
            ApplyFilter();
        });
        GoBackCommand = new Command(async () => await Shell.Current.GoToAsync(".."));
    }

    public async Task LoadAsync(bool forceReload = false)
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        try
        {
            var session = await _sessionService.RestoreSessionAsync();
            var live = session != null ? await _authService.GetUserAsync(session.Username) ?? session : null;
            IsAuthorizedAdmin = live?.Role == Role.Admin;
            _actingAdminUsername = IsAuthorizedAdmin ? live!.Username : null;

            if (!IsAuthorizedAdmin)
            {
                _hasLoaded = false;
                StatusErrorMessage = "Only an Admin can configure party PO/GRN requirements.";
                return;
            }

            var adminKey = live!.Username.Trim();
            var dataVersion = _salesService.DataVersion;
            if (!forceReload &&
                _hasLoaded &&
                _loadedDataVersion == dataVersion &&
                string.Equals(_loadedAdminKey, adminKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            IsBusy = true;
            await ReloadRulesAndGroupsAsync();
            _loadedDataVersion = _salesService.DataVersion;
            _loadedAdminKey = adminKey;
            _hasLoaded = true;
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Failed to load party rules: {ex.Message}";
            Logger.Error("PartyRules LoadAsync failed", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ReloadRulesAndGroupsAsync()
    {
        var bookTask = _salesService.GetPartyRuleBookAsync();
        var discoveredTask = _salesService.GetDiscoveredPartyGroupsAsync();
        await Task.WhenAll(bookTask, discoveredTask);

        var book = await bookTask;
        var discovered = await discoveredTask;

        _defaultOtherPartiesMode = book.DefaultOtherPartiesMode;
        OnPropertyChanged(nameof(IsOtherExcel));
        OnPropertyChanged(nameof(IsOtherGrnOnly));
        OnPropertyChanged(nameof(IsOtherPoGrn));
        OnPropertyChanged(nameof(IsOtherNotRequired));

        var (builtGroups, builtOverrides) = await Task.Run(() =>
        {
            var groups = new List<PartyGroupRuleRow>(discovered.Count);
            foreach (var g in discovered)
            {
                var sample = g.SampleBranches.Count > 0 ? $" · e.g. {string.Join(", ", g.SampleBranches.Take(2))}" : string.Empty;
                var meta = $"{g.TotalBillsCount:N0} bills · {g.BranchCount} locations{sample}";
                groups.Add(new PartyGroupRuleRow(
                    g.GroupKey,
                    g.DisplayName,
                    g.ActiveMode,
                    g.IsExplicitRule,
                    g.TotalBillsCount,
                    g.BranchCount,
                    meta));
            }

            var overrides = new List<OverrideRuleRow>(book.LocationRules.Count + book.SaleRules.Count);
            foreach (var loc in book.LocationRules.OrderByDescending(l => l.UpdatedAtUtc))
            {
                overrides.Add(new OverrideRuleRow(
                    loc.LocationKey,
                    loc.DisplayName,
                    "Location override",
                    loc.Mode,
                    IsLocationOverride: true));
            }
            foreach (var sale in book.SaleRules.OrderByDescending(s => s.UpdatedAtUtc))
            {
                overrides.Add(new OverrideRuleRow(
                    sale.SaleKey,
                    $"Bill #{sale.BillRefNo}",
                    $"Selected sale override · {sale.PartyName}",
                    sale.Mode,
                    IsLocationOverride: false));
            }

            return (groups, overrides);
        });

        _allGroups.Clear();
        _allGroups.AddRange(builtGroups);
        Overrides.ReplaceRange(builtOverrides);
        OnPropertyChanged(nameof(HasOverrides));

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var q = SearchQuery?.Trim() ?? string.Empty;
        IEnumerable<PartyGroupRuleRow> filtered = _allGroups;

        if (!string.IsNullOrEmpty(q))
        {
            var terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            filtered = filtered.Where(g =>
                terms.All(t =>
                    g.DisplayName.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                    g.GroupKey.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                    g.MetaLine.Contains(t, StringComparison.OrdinalIgnoreCase)));
        }

        // Always keep PO + GRN first, then GRN Only, then Not Needed / others.
        var ranked = filtered
            .OrderBy(g => g.ActiveMode.GetSortRank())
            .ThenByDescending(g => g.IsExplicitRule)
            .ThenByDescending(g => g.TotalBillsCount)
            .ThenBy(g => g.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!string.IsNullOrEmpty(q))
        {
            _remainingGroupsCount = 0;
            HasMoreGroups = false;
            OnPropertyChanged(nameof(LoadMoreGroupsText));
            Groups.ReplaceRange(ranked);
            return;
        }

        var visible = new List<PartyGroupRuleRow>(Math.Min(ranked.Count, _visibleUnsearchedLimit + 20));
        int unsearchedTailCount = 0;
        foreach (var item in ranked)
        {
            if (item.IsExplicitRule || item.ActiveMode != DocumentRequirementMode.NotRequired)
            {
                visible.Add(item);
                continue;
            }

            if (unsearchedTailCount < _visibleUnsearchedLimit)
            {
                visible.Add(item);
                unsearchedTailCount++;
            }
        }

        _remainingGroupsCount = Math.Max(0, ranked.Count - visible.Count);
        HasMoreGroups = _remainingGroupsCount > 0;
        OnPropertyChanged(nameof(LoadMoreGroupsText));
        Groups.ReplaceRange(visible);
    }

    private async Task SetDefaultOtherAsync(string? key)
    {
        if (!IsAuthorizedAdmin)
            return;

        DocumentRequirementMode? target = key switch
        {
            "GrnOnly" => DocumentRequirementMode.GrnOnlyRequired,
            "PoGrn" => DocumentRequirementMode.PoAndGrnRequired,
            "None" => DocumentRequirementMode.NotRequired,
            _ => null
        };

        IsBusy = true;
        SuccessMessage = null;
        StatusErrorMessage = null;
        try
        {
            var res = await _salesService.UpdateDefaultOtherPartiesModeAsync(target, _actingAdminUsername);
            if (!res.Success)
            {
                StatusErrorMessage = res.ErrorMessage;
                return;
            }

            await ReloadRulesAndGroupsAsync();
            SuccessMessage = res.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SetGroupModeAsync(PartyGroupRuleRow? row, DocumentRequirementMode mode)
    {
        if (row == null || !IsAuthorizedAdmin)
            return;

        IsBusy = true;
        SuccessMessage = null;
        StatusErrorMessage = null;
        try
        {
            var res = await _salesService.UpdatePartyGroupRuleAsync(
                row.GroupKey,
                row.DisplayName,
                mode,
                _actingAdminUsername);

            if (!res.Success)
            {
                StatusErrorMessage = res.ErrorMessage;
                return;
            }

            await ReloadRulesAndGroupsAsync();
            SuccessMessage = res.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RemoveOverrideAsync(OverrideRuleRow? ov)
    {
        if (ov == null || !IsAuthorizedAdmin)
            return;

        IsBusy = true;
        SuccessMessage = null;
        StatusErrorMessage = null;
        try
        {
            var res = ov.IsLocationOverride
                ? await _salesService.RemoveLocationRuleAsync(ov.Key, _actingAdminUsername)
                : await _salesService.RemoveSaleRuleAsync(ov.Key, _actingAdminUsername);

            if (!res.Success)
            {
                StatusErrorMessage = res.ErrorMessage;
                return;
            }

            await ReloadRulesAndGroupsAsync();
            SuccessMessage = res.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
