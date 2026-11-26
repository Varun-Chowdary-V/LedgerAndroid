using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;

namespace LedgerAndroid.Src.ViewModels;

public sealed class SettingsViewModel : BaseViewModel
{
    public const string Route = "SettingsPage";
    public const string ThemePreferenceKey = "app_theme";

    private readonly ISessionService _sessionService;
    private readonly IAuthService _authService;
    private readonly IDeviceLockService _deviceLockService;
    private readonly ICloudHubService _cloudHub;
    private readonly ISalesService _salesService;
    private readonly IReportExportService _reportExport;

    private AppTheme _selectedTheme;
    private bool _isAdmin;
    private string? _actingUsername;
    private bool _isInitializing;
    private bool _isPhoneLockEnabled;
    private bool _isDeviceLockAvailable;
    private bool _isSavePasswordEnabled;
    private string _signedInLabel = string.Empty;
    private string _cloudHubUrl = string.Empty;
    private string _cloudHubApiKey = string.Empty;
    private bool _hasSavedCloudHubKey;
    private bool _isCloudHubConnected;
    private string _cloudHubStatusBadge = "Local device mode (Central Hub not configured)";
    private string _smtpHost = SmtpVerificationSender.DefaultHost;
    private string _smtpPortText = SmtpVerificationSender.DefaultPort.ToString();
    private string _smtpSenderEmail = string.Empty;
    private string _smtpAppPassword = string.Empty;
    private bool _hasSavedSmtpPassword;
    private string _retentionMonthsText = DataRetentionPolicy.DefaultRetentionMonths.ToString();
    private DataRetentionAction _retentionAction = DataRetentionAction.Compress;
    private bool _removeDuplicatesOnMerge = true;
    private RetentionArchiveSummary? _archiveSummary;
    private string? _exportedArchivePath;
    private string? _successMessage;
    private string? _statusErrorMessage;

    public bool IsSystemTheme => _selectedTheme == AppTheme.Unspecified;
    public bool IsLightTheme => _selectedTheme == AppTheme.Light;
    public bool IsDarkTheme => _selectedTheme == AppTheme.Dark;

    public bool IsAdmin
    {
        get => _isAdmin;
        private set => SetProperty(ref _isAdmin, value);
    }

    public bool IsDeviceLockAvailable
    {
        get => _isDeviceLockAvailable;
        private set => SetProperty(ref _isDeviceLockAvailable, value);
    }

    public bool IsPhoneLockEnabled
    {
        get => _isPhoneLockEnabled;
        set
        {
            if (SetProperty(ref _isPhoneLockEnabled, value) && !_isInitializing)
                _ = HandlePhoneLockToggleAsync(value);
        }
    }

    public bool IsSavePasswordEnabled
    {
        get => _isSavePasswordEnabled;
        set
        {
            if (SetProperty(ref _isSavePasswordEnabled, value) && !_isInitializing)
                _ = HandleSavePasswordToggleAsync(value);
        }
    }

    public string SignedInLabel
    {
        get => _signedInLabel;
        private set => SetProperty(ref _signedInLabel, value);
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

    public string SmtpHost
    {
        get => _smtpHost;
        set => SetProperty(ref _smtpHost, value);
    }

    public string SmtpPortText
    {
        get => _smtpPortText;
        set => SetProperty(ref _smtpPortText, value);
    }

    public string SmtpSenderEmail
    {
        get => _smtpSenderEmail;
        set => SetProperty(ref _smtpSenderEmail, value);
    }

    public string SmtpAppPassword
    {
        get => _smtpAppPassword;
        set => SetProperty(ref _smtpAppPassword, value);
    }

    public string SmtpPasswordPlaceholder => _hasSavedSmtpPassword
        ? "Saved app password hidden (type new to replace)"
        : "Enter email app password";

    public string CloudHubUrl
    {
        get => _cloudHubUrl;
        set => SetProperty(ref _cloudHubUrl, value);
    }

    public string CloudHubApiKey
    {
        get => _cloudHubApiKey;
        set => SetProperty(ref _cloudHubApiKey, value);
    }

    public string CloudHubKeyPlaceholder => _hasSavedCloudHubKey
        ? "Saved sync key hidden (type new to replace)"
        : "Enter Apps Script SYNC_KEY";

    public bool IsCloudHubConnected
    {
        get => _isCloudHubConnected;
        private set => SetProperty(ref _isCloudHubConnected, value);
    }

    public string CloudHubStatusBadge
    {
        get => _cloudHubStatusBadge;
        private set => SetProperty(ref _cloudHubStatusBadge, value);
    }

    public string RetentionMonthsText
    {
        get => _retentionMonthsText;
        set
        {
            if (SetProperty(ref _retentionMonthsText, value))
            {
                OnPropertyChanged(nameof(RetentionPreviewCaption));
                OnPropertyChanged(nameof(IsRetention1M));
                OnPropertyChanged(nameof(IsRetention3M));
                OnPropertyChanged(nameof(IsRetention6M));
                OnPropertyChanged(nameof(IsRetention12M));
                OnPropertyChanged(nameof(IsRetention24M));
                OnPropertyChanged(nameof(IsRetention36M));
            }
        }
    }

    public bool IsRetention1M => RetentionMonthsText.Trim() == "1";
    public bool IsRetention3M => RetentionMonthsText.Trim() == "3";
    public bool IsRetention6M => RetentionMonthsText.Trim() == "6";
    public bool IsRetention12M => RetentionMonthsText.Trim() == "12";
    public bool IsRetention24M => RetentionMonthsText.Trim() == "24";
    public bool IsRetention36M => RetentionMonthsText.Trim() == "36";

    public bool IsCompressAction => _retentionAction == DataRetentionAction.Compress;
    public bool IsDeleteAction => _retentionAction == DataRetentionAction.Delete;

    public bool RemoveDuplicatesOnMerge
    {
        get => _removeDuplicatesOnMerge;
        set => SetProperty(ref _removeDuplicatesOnMerge, value);
    }

    public string RetentionPreviewCaption
    {
        get
        {
            if (!int.TryParse(RetentionMonthsText?.Trim(), out int months) || months < DataRetentionPolicy.MinimumRetentionMonths)
                return $"Minimum retention period is {DataRetentionPolicy.MinimumRetentionMonths} month.";

            var cutoff = DateTime.Today.AddMonths(-Math.Min(months, DataRetentionPolicy.MaximumRetentionMonths));
            var actionText = _retentionAction == DataRetentionAction.Compress
                ? "Compressed (.json.gz)"
                : "Deleted permanently";
            return $"Keep bills from {cutoff:dd-MMM-yyyy} onward · Older data (> {months}m): {actionText}";
        }
    }

    public bool HasCompressedArchive => (_archiveSummary?.TotalArchivedRecords ?? 0) > 0;

    public string ArchiveStatusCaption
    {
        get
        {
            if (_archiveSummary == null || _archiveSummary.TotalArchivedRecords == 0)
                return "Compressed Archive: empty (no bills archived yet).";

            var sizeKb = Math.Max(1, _archiveSummary.CompressedBytes / 1024.0);
            var rawNote = _archiveSummary.UncompressedBytes > 0
                ? $" vs {Math.Max(1, _archiveSummary.UncompressedBytes / 1024.0):N0} KB raw"
                : string.Empty;
            var span = _archiveSummary.OldestBillDate.HasValue && _archiveSummary.NewestBillDate.HasValue
                ? $" ({_archiveSummary.OldestBillDate.Value:dd MMM yy} – {_archiveSummary.NewestBillDate.Value:dd MMM yy})"
                : string.Empty;
            return $"Compressed Archive: {_archiveSummary.ArchivedSalesCount:N0} sales, {_archiveSummary.ArchivedReturnsCount:N0} returns, {_archiveSummary.ArchivedAmendmentsCount:N0} amendments{span} · {sizeKb:N0} KB{rawNote}";
        }
    }

    public bool HasExportedArchiveFile => !string.IsNullOrWhiteSpace(_exportedArchivePath) && File.Exists(_exportedArchivePath);

    public ICommand SetThemeCommand { get; }
    public ICommand OpenProfileCommand { get; }
    public ICommand OpenResetPasswordCommand { get; }
    public ICommand OpenManageAccountsCommand { get; }
    public ICommand ClearSavedCredentialsCommand { get; }
    public ICommand SaveAndTestCloudHubCommand { get; }
    public ICommand SyncCloudHubCommand { get; }
    public ICommand ClearCloudHubCommand { get; }
    public ICommand SaveSmtpSettingsCommand { get; }
    public ICommand SetRetentionMonthsCommand { get; }
    public ICommand SetRetentionActionCommand { get; }
    public ICommand SaveRetentionPolicyCommand { get; }
    public ICommand RunRetentionCleanupCommand { get; }
    public ICommand ExportCompressedArchiveCommand { get; }
    public ICommand OpenExportedArchiveCommand { get; }
    public ICommand DeleteCompressedArchiveCommand { get; }
    public ICommand SignOutCommand { get; }

    public SettingsViewModel(
        ISessionService sessionService,
        IAuthService authService,
        IDeviceLockService deviceLockService,
        ICloudHubService cloudHub,
        ISalesService salesService,
        IReportExportService reportExport)
    {
        _sessionService = sessionService;
        _authService = authService;
        _deviceLockService = deviceLockService;
        _cloudHub = cloudHub;
        _salesService = salesService;
        _reportExport = reportExport;
        _selectedTheme = LoadSavedTheme();

        SetThemeCommand = new Command<string>(ApplyTheme);
        OpenProfileCommand = new Command(async () => await Shell.Current.GoToAsync(ProfileViewModel.Route));
        OpenResetPasswordCommand = new Command(async () => await Shell.Current.GoToAsync(ResetPasswordViewModel.Route));
        OpenManageAccountsCommand = new Command(async () => await Shell.Current.GoToAsync(ManageAccountsViewModel.Route));
        ClearSavedCredentialsCommand = new Command(async () => await ClearSavedCredentialsAsync());
        SaveAndTestCloudHubCommand = new Command(async () => await SaveAndTestCloudHubAsync());
        SyncCloudHubCommand = new Command(async () => await SyncCloudHubAsync());
        ClearCloudHubCommand = new Command(async () => await ClearCloudHubAsync());
        SaveSmtpSettingsCommand = new Command(async () => await SaveSmtpSettingsAsync());
        SetRetentionMonthsCommand = new Command<string>(m => RetentionMonthsText = string.IsNullOrWhiteSpace(m) ? "1" : m);
        SetRetentionActionCommand = new Command<string>(a =>
        {
            _retentionAction = string.Equals(a, "Delete", StringComparison.OrdinalIgnoreCase)
                ? DataRetentionAction.Delete
                : DataRetentionAction.Compress;
            OnPropertyChanged(nameof(IsCompressAction));
            OnPropertyChanged(nameof(IsDeleteAction));
            OnPropertyChanged(nameof(RetentionPreviewCaption));
        });
        SaveRetentionPolicyCommand = new Command(async () => await SaveRetentionPolicyAsync(runCleanupNow: false));
        RunRetentionCleanupCommand = new Command(async () => await SaveRetentionPolicyAsync(runCleanupNow: true));
        ExportCompressedArchiveCommand = new Command(async () => await ExportCompressedArchiveAsync());
        OpenExportedArchiveCommand = new Command(async () => await OpenExportedArchiveAsync());
        DeleteCompressedArchiveCommand = new Command(async () => await DeleteCompressedArchiveAsync());
        SignOutCommand = new Command(async () => await SignOutAsync());
    }

    public async Task LoadAsync()
    {
        _isInitializing = true;
        IsBusy = true;
        SuccessMessage = null;
        StatusErrorMessage = null;

        try
        {
            IsDeviceLockAvailable = await _deviceLockService.IsDeviceLockAvailableAsync();
            IsPhoneLockEnabled = _deviceLockService.IsPhoneLockEnabled && IsDeviceLockAvailable;
            IsSavePasswordEnabled = _sessionService.IsSavePasswordEnabled;

            var session = await _sessionService.RestoreSessionAsync();
            if (session != null)
            {
                var stored = await _authService.GetUserAsync(session.Username) ?? session;
                _actingUsername = stored.Username;
                IsAdmin = stored.Role == Role.Admin;
                SignedInLabel = $"{stored.DisplayName} (@{stored.Username}) · {stored.RoleDisplay}";
            }

            if (IsAdmin)
            {
                var hubConfig = await _cloudHub.LoadConfigAsync();
                CloudHubUrl = hubConfig.HubUrl;
                CloudHubApiKey = string.Empty;
                _hasSavedCloudHubKey = hubConfig.HasSavedApiKey;
                IsCloudHubConnected = hubConfig.IsConfigured;
                CloudHubStatusBadge = hubConfig.IsConfigured
                    ? "Active: Google Drive & Email Hub configured"
                    : "Local device mode (Central Hub not configured)";
                OnPropertyChanged(nameof(CloudHubKeyPlaceholder));

                var (host, port, senderEmail, hasSavedPassword) = await SmtpVerificationSender.LoadConfigAsync();
                SmtpHost = host;
                SmtpPortText = port.ToString();
                SmtpSenderEmail = senderEmail;
                SmtpAppPassword = string.Empty;
                _hasSavedSmtpPassword = hasSavedPassword;
                OnPropertyChanged(nameof(SmtpPasswordPlaceholder));

                var policy = await _salesService.GetRetentionPolicyAsync();
                RetentionMonthsText = policy.GetEffectiveMonths().ToString();
                _retentionAction = policy.Action;
                RemoveDuplicatesOnMerge = policy.RemoveDuplicatesOnMerge;
                OnPropertyChanged(nameof(IsCompressAction));
                OnPropertyChanged(nameof(IsDeleteAction));
                OnPropertyChanged(nameof(RetentionPreviewCaption));

                await RefreshArchiveSummaryAsync();
            }

            RefreshThemeFlags();
        }
        finally
        {
            _isInitializing = false;
            IsBusy = false;
        }
    }

    private async Task SaveAndTestCloudHubAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        if (!IsAdmin)
        {
            StatusErrorMessage = "Only an Admin can configure the Central Hub.";
            return;
        }

        IsBusy = true;
        try
        {
            var save = await _cloudHub.SaveConfigAsync(
                CloudHubUrl,
                string.IsNullOrWhiteSpace(CloudHubApiKey) ? null : CloudHubApiKey);

            if (!save.Success)
            {
                StatusErrorMessage = save.ErrorMessage;
                return;
            }

            if (!string.IsNullOrWhiteSpace(CloudHubApiKey))
                _hasSavedCloudHubKey = true;

            CloudHubApiKey = string.Empty;
            OnPropertyChanged(nameof(CloudHubKeyPlaceholder));

            if (!_cloudHub.IsConfigured)
            {
                IsCloudHubConnected = false;
                CloudHubStatusBadge = "Local device mode (Central Hub cleared)";
                SuccessMessage = save.Message;
                return;
            }

            var ping = await _cloudHub.TestConnectionAsync();
            if (!ping.Success)
            {
                IsCloudHubConnected = false;
                CloudHubStatusBadge = "Hub URL saved, connection check failed";
                StatusErrorMessage = ping.ErrorMessage;
                return;
            }

            IsCloudHubConnected = true;
            var fileNote = string.IsNullOrWhiteSpace(ping.FileName)
                ? "No .xlsx uploaded yet in folder"
                : ping.FileName;
            CloudHubStatusBadge = $"Connected · Drive Folder '{ping.FolderName}' · {fileNote}";
            SuccessMessage = $"Connected to Google Drive Hub '{ping.FolderName}' ({fileNote}, {ping.UsersCount} accounts, {ping.DeltasCount} updates).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SyncCloudHubAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        if (!IsAdmin)
        {
            StatusErrorMessage = "Only an Admin can run full hub synchronization.";
            return;
        }

        if (!_cloudHub.IsConfigured)
        {
            StatusErrorMessage = "Configure and save the Central Hub URL and Sync Key first.";
            return;
        }

        IsBusy = true;
        try
        {
            var userSync = await _authService.SyncWithCloudAsync();
            if (!userSync.Success)
            {
                StatusErrorMessage = userSync.ErrorMessage;
                return;
            }

            var refresh = await _salesService.RefreshAsync();
            if (!refresh.Success)
            {
                StatusErrorMessage = $"Accounts synced, but workbook sync failed: {refresh.ErrorMessage}";
                return;
            }

            var users = await _authService.GetAllUsersAsync();
            IsCloudHubConnected = true;
            CloudHubStatusBadge = $"Synced {DateTime.Now:HH:mm} · {refresh.SalesCount:N0} sales, {users.Count} users";
            SuccessMessage = $"Synced Google Drive Hub: {refresh.SalesCount:N0} sales, {refresh.ReturnsCount:N0} returns, {users.Count} user accounts.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ClearCloudHubAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        if (!IsAdmin)
        {
            StatusErrorMessage = "Only an Admin can modify Central Hub settings.";
            return;
        }

        IsBusy = true;
        try
        {
            await _cloudHub.SaveConfigAsync(string.Empty, null);
            CloudHubUrl = string.Empty;
            CloudHubApiKey = string.Empty;
            _hasSavedCloudHubKey = false;
            IsCloudHubConnected = false;
            CloudHubStatusBadge = "Local device mode (Central Hub cleared)";
            OnPropertyChanged(nameof(CloudHubKeyPlaceholder));
            SuccessMessage = "Central Hub disconnected. App returned to local device mode.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SaveSmtpSettingsAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        if (!IsAdmin)
        {
            StatusErrorMessage = "Only an Admin can update verification email settings.";
            return;
        }

        if (!int.TryParse(SmtpPortText?.Trim(), out var port) || port <= 0 || port > 65535)
        {
            StatusErrorMessage = "Enter a valid SMTP port (e.g. 587 or 465).";
            return;
        }

        IsBusy = true;
        try
        {
            await SmtpVerificationSender.SaveConfigAsync(
                SmtpHost,
                port,
                SmtpSenderEmail,
                string.IsNullOrEmpty(SmtpAppPassword) ? null : SmtpAppPassword);

            if (!string.IsNullOrEmpty(SmtpAppPassword))
                _hasSavedSmtpPassword = true;

            SmtpAppPassword = string.Empty;
            OnPropertyChanged(nameof(SmtpPasswordPlaceholder));
            SuccessMessage = "Verification email (SMTP) settings saved.";
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Failed to save email settings: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SaveRetentionPolicyAsync(bool runCleanupNow)
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        if (!IsAdmin)
        {
            StatusErrorMessage = "Only an Admin can configure data retention and cleanup.";
            return;
        }

        if (!int.TryParse(RetentionMonthsText?.Trim(), out int months) || months < DataRetentionPolicy.MinimumRetentionMonths)
        {
            StatusErrorMessage = $"Retention period cannot be less than {DataRetentionPolicy.MinimumRetentionMonths} month.";
            return;
        }

        if (months > DataRetentionPolicy.MaximumRetentionMonths)
        {
            StatusErrorMessage = $"Retention period cannot exceed {DataRetentionPolicy.MaximumRetentionMonths} months.";
            return;
        }

        IsBusy = true;
        try
        {
            var saveRes = await _salesService.UpdateRetentionPolicyAsync(
                months,
                _retentionAction,
                RemoveDuplicatesOnMerge,
                _actingUsername);

            if (!saveRes.Success)
            {
                StatusErrorMessage = saveRes.ErrorMessage;
                return;
            }

            if (!runCleanupNow)
            {
                SuccessMessage = saveRes.Message;
                return;
            }

            var cleanup = await _salesService.RunDeduplicationAndRetentionAsync(syncToCloud: true);
            await RefreshArchiveSummaryAsync();

            if (!cleanup.Success)
            {
                StatusErrorMessage = cleanup.ErrorMessage;
                return;
            }

            SuccessMessage = cleanup.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExportCompressedArchiveAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;
        IsBusy = true;

        try
        {
            var result = await _salesService.ExportCompressedArchiveAsync();
            if (!result.Success)
            {
                StatusErrorMessage = result.ErrorMessage;
                return;
            }

            _exportedArchivePath = result.FilePath;
            OnPropertyChanged(nameof(HasExportedArchiveFile));
            SuccessMessage = result.Message;

#if !WINDOWS
            if (!string.IsNullOrWhiteSpace(result.FilePath))
                await _reportExport.OpenOrShareFileAsync(result.FilePath);
#endif
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task OpenExportedArchiveAsync()
    {
        if (string.IsNullOrWhiteSpace(_exportedArchivePath))
            return;

        var res = await _reportExport.OpenOrShareFileAsync(_exportedArchivePath);
        if (!res.Success)
            StatusErrorMessage = res.ErrorMessage;
    }

    private async Task DeleteCompressedArchiveAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;
        IsBusy = true;

        try
        {
            var res = await _salesService.DeleteCompressedArchiveAsync();
            await RefreshArchiveSummaryAsync();
            if (res.Success)
                SuccessMessage = res.Message;
            else
                StatusErrorMessage = res.ErrorMessage;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshArchiveSummaryAsync()
    {
        _archiveSummary = await _salesService.GetRetentionArchiveSummaryAsync();
        OnPropertyChanged(nameof(HasCompressedArchive));
        OnPropertyChanged(nameof(ArchiveStatusCaption));
    }

    private async Task HandlePhoneLockToggleAsync(bool enabled)
    {
        SuccessMessage = null;
        StatusErrorMessage = null;
        IsBusy = true;

        try
        {
            if (!enabled)
            {
                _deviceLockService.IsPhoneLockEnabled = false;
                SuccessMessage = "Phone lock authentication disabled.";
                return;
            }

            var available = await _deviceLockService.IsDeviceLockAvailableAsync();
            if (!available)
            {
                _isInitializing = true;
                IsPhoneLockEnabled = false;
                _isInitializing = false;
                StatusErrorMessage = "No phone PIN, pattern, or biometric lock is configured on this device.";
                return;
            }

            var auth = await _deviceLockService.AuthenticateAsync(
                "Enable Phone Lock",
                "Verify your device lock to protect app access");

            if (auth.Success)
            {
                _deviceLockService.IsPhoneLockEnabled = true;
                SuccessMessage = "Phone lock authentication enabled.";
            }
            else
            {
                _isInitializing = true;
                IsPhoneLockEnabled = false;
                _isInitializing = false;
                StatusErrorMessage = auth.ErrorMessage;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task HandleSavePasswordToggleAsync(bool enabled)
    {
        SuccessMessage = null;
        StatusErrorMessage = null;
        IsBusy = true;

        try
        {
            if (!enabled)
            {
                await _sessionService.ClearSavedCredentialsAsync();
                SuccessMessage = "Saved password removed from device storage.";
            }
            else
            {
                Preferences.Default.Set("save_password_enabled", true);
                SuccessMessage = "Password saving enabled for next sign in.";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ClearSavedCredentialsAsync()
    {
        IsBusy = true;
        try
        {
            await _sessionService.ClearSavedCredentialsAsync();
            _isInitializing = true;
            IsSavePasswordEnabled = false;
            _isInitializing = false;
            StatusErrorMessage = null;
            SuccessMessage = "Saved credentials cleared.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public static AppTheme LoadSavedTheme()
    {
        var raw = Preferences.Default.Get(ThemePreferenceKey, 0);
        return raw switch
        {
            1 => AppTheme.Light,
            2 => AppTheme.Dark,
            _ => AppTheme.Unspecified
        };
    }

    public static void ApplySavedThemeOnStartup()
    {
        if (Application.Current != null)
            Application.Current.UserAppTheme = LoadSavedTheme();
    }

    private void ApplyTheme(string? mode)
    {
        var target = mode switch
        {
            "Light" => AppTheme.Light,
            "Dark" => AppTheme.Dark,
            _ => AppTheme.Unspecified
        };

        _selectedTheme = target;
        Preferences.Default.Set(ThemePreferenceKey, target switch
        {
            AppTheme.Light => 1,
            AppTheme.Dark => 2,
            _ => 0
        });

        if (Application.Current != null)
            Application.Current.UserAppTheme = target;

        RefreshThemeFlags();
    }

    private void RefreshThemeFlags()
    {
        OnPropertyChanged(nameof(IsSystemTheme));
        OnPropertyChanged(nameof(IsLightTheme));
        OnPropertyChanged(nameof(IsDarkTheme));
    }

    private async Task SignOutAsync()
    {
        await _sessionService.ClearSessionAsync();
        await Shell.Current.GoToAsync("//LoginPage");
        (Shell.Current as AppShell)?.ApplyRole(null);
    }
}