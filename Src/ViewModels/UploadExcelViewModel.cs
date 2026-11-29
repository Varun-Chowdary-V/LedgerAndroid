using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.ViewModels;

public sealed class UploadExcelViewModel : BaseViewModel
{
    public const string Route = "UploadExcelPage";

    private readonly ISalesService _salesService;
    private readonly ISessionService _sessionService;
    private readonly IAuthService _authService;
    private readonly ICloudHubService _cloudHub;

    private bool _hasLoaded;
    private long _loadedSalesVersion = -1;
    private long _loadedAuthVersion = -1;
    private string _loadedUserKey = string.Empty;
    private bool _isAuthorizedAdmin;
    private bool _mergeWithExisting = true;
    private string _activeWorkbookName = string.Empty;
    private string _retentionPolicyCaption = "Auto-dedupe ON · Minimum 1 month retention";
    private string _loadingText = "Importing Excel workbook...";
    private string? _successMessage;
    private string? _statusErrorMessage;

    public bool IsAuthorizedAdmin
    {
        get => _isAuthorizedAdmin;
        private set => SetProperty(ref _isAuthorizedAdmin, value);
    }

    public string RetentionPolicyCaption
    {
        get => _retentionPolicyCaption;
        private set => SetProperty(ref _retentionPolicyCaption, value);
    }

    public bool MergeWithExisting
    {
        get => _mergeWithExisting;
        set
        {
            if (SetProperty(ref _mergeWithExisting, value))
            {
                OnPropertyChanged(nameof(MergeModeTitle));
                OnPropertyChanged(nameof(MergeModeDescription));
                OnPropertyChanged(nameof(UploadButtonText));
            }
        }
    }

    public string MergeModeTitle => MergeWithExisting
        ? "Merge with Existing Excel & Entered Data (Recommended)"
        : "Replace Entire Register (Reset Old Rows)";

    public string MergeModeDescription => MergeWithExisting
        ? "Daily/weekly Excel files add new bills, update changed rows, and preserve existing history, PO/GRN entries, payments, returns & amendments."
        : "Warning: replaces existing Excel rows and clears previous mobile bill entries with only the selected workbook.";

    public string UploadButtonText => MergeWithExisting
        ? "Choose & Merge Excel (.xlsx)"
        : "Choose & Replace Excel (.xlsx)";

    public bool HasUploadedWorkbook => !string.IsNullOrWhiteSpace(_activeWorkbookName);

    public string WorkbookSourceCaption => HasUploadedWorkbook
        ? (_cloudHub.IsConfigured ? $"Google Drive Hub: {_activeWorkbookName}" : $"Uploaded: {_activeWorkbookName}")
        : (_cloudHub.IsConfigured
            ? "Google Drive Hub configured (tap Refresh or upload an .xlsx)"
            : "Bundled register: Sri_Indira_Marketing_Sales_Register_Oct-2026.xlsx");

    public string LoadingText
    {
        get => _loadingText;
        private set => SetProperty(ref _loadingText, value);
    }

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

    public ICommand UploadExcelCommand { get; }
    public ICommand RestoreDefaultCommand { get; }
    public ICommand OpenRetentionSettingsCommand { get; }
    public ICommand GoBackToDashboardCommand { get; }

    public UploadExcelViewModel(
        ISalesService salesService,
        ISessionService sessionService,
        IAuthService authService,
        ICloudHubService cloudHub)
    {
        _salesService = salesService;
        _sessionService = sessionService;
        _authService = authService;
        _cloudHub = cloudHub;

        UploadExcelCommand = new Command(async () => await UploadExcelAsync());
        RestoreDefaultCommand = new Command(async () => await RestoreDefaultAsync());
        OpenRetentionSettingsCommand = new Command(async () => await Shell.Current.GoToAsync(SettingsViewModel.Route));
        GoBackToDashboardCommand = new Command(async () => await Shell.Current.GoToAsync("//AdminDashboard"));
    }

    public async Task LoadAsync(bool forceReload = false)
    {
        RefreshWorkbookState();

        try
        {
            var session = await _sessionService.RestoreSessionAsync();
            var liveUser = session != null ? await _authService.GetUserAsync(session.Username) ?? session : null;
            var userKey = liveUser?.Username?.Trim() ?? string.Empty;
            var salesVersion = _salesService.DataVersion;
            var authVersion = _authService.DataVersion;

            if (!forceReload &&
                _hasLoaded &&
                _loadedSalesVersion == salesVersion &&
                _loadedAuthVersion == authVersion &&
                string.Equals(_loadedUserKey, userKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            IsBusy = true;
            LoadingText = "Checking workbook status...";
            SuccessMessage = null;
            StatusErrorMessage = null;

            IsAuthorizedAdmin = liveUser?.Role == Role.Admin;

            if (!IsAuthorizedAdmin)
                StatusErrorMessage = "Only an Admin can upload or replace the sales register workbook.";

            if (IsAuthorizedAdmin)
            {
                var policy = await _salesService.GetRetentionPolicyAsync();
                var dedupeText = policy.RemoveDuplicatesOnMerge ? "Auto-dedupe ON" : "Auto-dedupe OFF";
                var actionText = policy.Action == DataRetentionAction.Compress ? "Compress older" : "Delete older";
                RetentionPolicyCaption = $"{dedupeText} · Keep last {policy.GetEffectiveMonths()} month(s) ({actionText})";
            }

            RefreshWorkbookState();
            _loadedSalesVersion = _salesService.DataVersion;
            _loadedAuthVersion = _authService.DataVersion;
            _loadedUserKey = userKey;
            _hasLoaded = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RefreshWorkbookState()
    {
        _activeWorkbookName = Preferences.Default.Get(Constants.UploadedWorkbookNamePrefKey, string.Empty);
        OnPropertyChanged(nameof(HasUploadedWorkbook));
        OnPropertyChanged(nameof(WorkbookSourceCaption));
    }

    private async Task UploadExcelAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        if (!IsAuthorizedAdmin)
        {
            StatusErrorMessage = "Only an Admin can upload Excel files.";
            return;
        }

        try
        {
            var excelFileType = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                {
                    DevicePlatform.Android, new[]
                    {
                        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                        "application/vnd.ms-excel.sheet.macroEnabled.12",
                        "application/vnd.ms-excel",
                        "application/octet-stream"
                    }
                },
                { DevicePlatform.WinUI, new[] { ".xlsx", ".xlsm" } },
                { DevicePlatform.iOS, new[] { "org.openxmlformats.spreadsheetml.sheet", "com.microsoft.excel.xls" } },
                { DevicePlatform.MacCatalyst, new[] { "org.openxmlformats.spreadsheetml.sheet", "com.microsoft.excel.xls" } }
            });

            var pickResult = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Select Sales Register Excel (.xlsx)",
                FileTypes = excelFileType
            });

            if (pickResult == null)
                return;

            await using var pickedStream = await pickResult.OpenReadAsync();
            await ImportWorkbookStreamAsync(pickedStream, pickResult.FileName);
        }
        catch (PermissionException ex)
        {
            StatusErrorMessage = $"Storage access permission denied: {ex.Message}";
            Logger.Error("Excel upload permission error", ex);
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Excel upload failed: {ex.Message}";
            Logger.Error("Excel upload error", ex);
        }
    }

    public async Task ImportWorkbookStreamAsync(Stream excelStream, string fileName)
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        if (!IsAuthorizedAdmin)
        {
            StatusErrorMessage = "Only an Admin can upload Excel files.";
            return;
        }

        if (IsBusy)
            return;

        LoadingText = MergeWithExisting
            ? $"Merging '{fileName}' with existing data..."
            : $"Importing '{fileName}'...";
        IsBusy = true;

        try
        {
            await Task.Yield();
            var result = await _salesService.UploadWorkbookAsync(excelStream, fileName, MergeWithExisting);

            if (!result.Success)
            {
                StatusErrorMessage = result.ErrorMessage;
                return;
            }

            RefreshWorkbookState();
            var extras = new List<string>();
            if (result.DuplicatesRemovedCount > 0)
                extras.Add($"{result.DuplicatesRemovedCount:N0} duplicate(s) removed");
            if (!string.IsNullOrWhiteSpace(result.RetentionSummaryNote))
                extras.Add(result.RetentionSummaryNote);
            var extraSuffix = extras.Count > 0 ? $" · {string.Join(" · ", extras)}" : string.Empty;

            SuccessMessage = result.WasMerged
                ? $"Merged '{fileName}': +{result.AddedSalesCount:N0} new, {result.UpdatedSalesCount:N0} updated, {result.PreservedSalesCount:N0} kept " +
                  $"· Total {result.SalesCount:N0} sales, {result.ReturnsCount:N0} returns (+{result.AddedReturnsCount:N0}), {result.AmendmentsCount:N0} amendments (+{result.AddedAmendmentsCount:N0}){extraSuffix}."
                : $"Loaded '{fileName}': {result.SalesCount:N0} sales, {result.ReturnsCount:N0} returns, {result.AmendmentsCount:N0} amendments{extraSuffix}.";
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Excel upload failed: {ex.Message}";
            Logger.Error("Excel stream import error", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RestoreDefaultAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        if (!IsAuthorizedAdmin)
        {
            StatusErrorMessage = "Only an Admin can reset the sales register workbook.";
            return;
        }

        LoadingText = _cloudHub.IsConfigured
            ? "Restoring bundled register to Google Drive..."
            : "Restoring bundled register...";
        IsBusy = true;

        try
        {
            var result = await _salesService.RestoreBundledWorkbookAsync();
            RefreshWorkbookState();

            if (result.Success)
            {
                SuccessMessage =
                    $"Restored bundled Oct-2026 register: {result.SalesCount:N0} sales, {result.ReturnsCount:N0} returns, {result.AmendmentsCount:N0} amendments.";
            }
            else
            {
                StatusErrorMessage = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Failed to restore default register: {ex.Message}";
            Logger.Error("Restore default workbook error", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
