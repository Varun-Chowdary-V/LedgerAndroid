using System.Collections.ObjectModel;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.ViewModels;

public sealed record UserAccountRow(
    string Username,
    string DisplayName,
    string FullName,
    Role Role,
    string RoleLabel,
    string? LinkedSalespersonId,
    string SalespersonBadge,
    string Email,
    string Phone,
    string SecurityQuestion,
    string ContactLine,
    bool IsActive,
    bool CanToggleActive)
{
    public bool IsInactive => !IsActive;
    public string StatusBadge => IsActive ? "Active" : "Inactive (Login Disabled)";
    public string ToggleActiveLabel => IsActive ? "Delete / Deactivate" : "Reactivate";
}

public sealed class ManageAccountsViewModel : BaseViewModel
{
    public const string Route = "ManageAccountsPage";

    private readonly IAuthService _authService;
    private readonly IAliasService _aliasService;
    private readonly ISessionService _sessionService;
    private readonly ISalesService _salesService;
    private readonly List<UserAccountRow> _allUsers = new();

    private string _searchQuery = string.Empty;
    private string _accountsSummary = string.Empty;
    private bool _isAuthorizedAdmin;
    private string? _actingAdminUsername;

    // Reset Password Target State
    private string? _resetTargetUsername;
    private string _adminResetPassword = string.Empty;
    private bool _hideAdminResetPassword = true;

    // Edit User / Salesperson Profile Target State
    private string? _editOriginalUsername;
    private string _editUsername = string.Empty;
    private string _editFullName = string.Empty;
    private Role _editRole = Role.Salesperson;
    private Salesperson? _editSelectedSalesperson;
    private string _editEmail = string.Empty;
    private string _editPhone = string.Empty;
    private string _editSecurityQuestion = "Default recovery PIN";
    private string _editSecurityAnswer = string.Empty;

    // Create User State
    private string _newUsername = string.Empty;
    private string _newFullName = string.Empty;
    private Role _newRole = Role.Salesperson;
    private Salesperson? _selectedSalesperson;
    private string _newEmail = string.Empty;
    private string _newPhone = string.Empty;
    private string _newPassword = string.Empty;
    private string _newRecoveryPin = string.Empty;

    private bool _hasLoaded;
    private long _loadedSalesVersion = -1;
    private long _loadedAuthVersion = -1;
    private string _loadedAdminKey = string.Empty;
    private string? _successMessage;
    private string? _statusErrorMessage;

    public ObservableRangeCollection<UserAccountRow> Users { get; } = new();
    public ObservableRangeCollection<Salesperson> Salespeople { get; } = new();

    public IReadOnlyList<Role> Roles { get; } = new[]
    {
        Role.Salesperson,
        Role.Admin
    };

    public IReadOnlyList<string> SecurityQuestions { get; } = new[]
    {
        "Default recovery PIN",
        "Branch city",
        "Last 4 digits of ID",
        "Favorite code word"
    };

    // ---- Reset target ----
    public string? ResetTargetUsername
    {
        get => _resetTargetUsername;
        private set
        {
            if (SetProperty(ref _resetTargetUsername, value))
                OnPropertyChanged(nameof(HasResetTarget));
        }
    }

    public bool HasResetTarget => !string.IsNullOrWhiteSpace(ResetTargetUsername);

    public string AdminResetPassword
    {
        get => _adminResetPassword;
        set => SetProperty(ref _adminResetPassword, value);
    }

    public bool HideAdminResetPassword
    {
        get => _hideAdminResetPassword;
        private set
        {
            if (SetProperty(ref _hideAdminResetPassword, value))
                OnPropertyChanged(nameof(ResetToggleLabel));
        }
    }

    public string ResetToggleLabel => HideAdminResetPassword ? "Show" : "Hide";

    // ---- Edit profile target ----
    public string? EditOriginalUsername
    {
        get => _editOriginalUsername;
        private set
        {
            if (SetProperty(ref _editOriginalUsername, value))
                OnPropertyChanged(nameof(HasEditTarget));
        }
    }

    public bool HasEditTarget => !string.IsNullOrWhiteSpace(EditOriginalUsername);

    public string EditUsername { get => _editUsername; set => SetProperty(ref _editUsername, value); }
    public string EditFullName { get => _editFullName; set => SetProperty(ref _editFullName, value); }

    public Role EditRole
    {
        get => _editRole;
        set
        {
            if (SetProperty(ref _editRole, value))
                OnPropertyChanged(nameof(IsEditSalespersonRole));
        }
    }

    public bool IsEditSalespersonRole => EditRole == Role.Salesperson;

    public Salesperson? EditSelectedSalesperson
    {
        get => _editSelectedSalesperson;
        set => SetProperty(ref _editSelectedSalesperson, value);
    }

    public string EditEmail { get => _editEmail; set => SetProperty(ref _editEmail, value); }
    public string EditPhone { get => _editPhone; set => SetProperty(ref _editPhone, value); }
    public string EditSecurityQuestion { get => _editSecurityQuestion; set => SetProperty(ref _editSecurityQuestion, value); }
    public string EditSecurityAnswer { get => _editSecurityAnswer; set => SetProperty(ref _editSecurityAnswer, value); }

    // ---- Create new account ----
    public string NewUsername { get => _newUsername; set => SetProperty(ref _newUsername, value); }
    public string NewFullName { get => _newFullName; set => SetProperty(ref _newFullName, value); }

    public Role NewRole
    {
        get => _newRole;
        set
        {
            if (SetProperty(ref _newRole, value))
                OnPropertyChanged(nameof(IsSalespersonRole));
        }
    }

    public bool IsSalespersonRole => NewRole == Role.Salesperson;

    public Salesperson? SelectedSalesperson
    {
        get => _selectedSalesperson;
        set
        {
            if (SetProperty(ref _selectedSalesperson, value) && value != null)
            {
                if (string.IsNullOrWhiteSpace(NewUsername))
                    NewUsername = value.Id;
                if (string.IsNullOrWhiteSpace(NewFullName))
                    NewFullName = value.DisplayName;
                if (string.IsNullOrWhiteSpace(NewPassword))
                    NewPassword = value.Id;
            }
        }
    }

    public string NewEmail { get => _newEmail; set => SetProperty(ref _newEmail, value); }
    public string NewPhone { get => _newPhone; set => SetProperty(ref _newPhone, value); }
    public string NewPassword { get => _newPassword; set => SetProperty(ref _newPassword, value); }
    public string NewRecoveryPin { get => _newRecoveryPin; set => SetProperty(ref _newRecoveryPin, value); }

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

    public event Action? ScrollToEditorRequested;

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                OnPropertyChanged(nameof(HasSearchQuery));
                ApplyUserFilter();
            }
        }
    }

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);

    public bool ShowAdminSearchHint => IsAuthorizedAdmin && !HasSearchQuery;

    public bool HasNoAccountsInView => IsAuthorizedAdmin && Users.Count == 0;

    public string AdminSearchHint =>
        $"Showing your account only. Search above by salesperson name, @username, or ID to view and modify any salesperson's login, contact details, or password ({Math.Max(0, _allUsers.Count - 1)} other accounts).";

    public string AccountsSummary
    {
        get => _accountsSummary;
        private set => SetProperty(ref _accountsSummary, value);
    }

    public bool IsAuthorizedAdmin
    {
        get => _isAuthorizedAdmin;
        private set
        {
            if (SetProperty(ref _isAuthorizedAdmin, value))
                OnPropertyChanged(nameof(ShowAdminSearchHint));
        }
    }

    public ICommand SelectEditTargetCommand { get; }
    public ICommand SaveProfileEditCommand { get; }
    public ICommand CancelEditTargetCommand { get; }
    public ICommand SelectResetTargetCommand { get; }
    public ICommand ToggleResetPasswordCommand { get; }
    public ICommand ConfirmAdminResetCommand { get; }
    public ICommand CancelAdminResetCommand { get; }
    public ICommand ToggleUserActiveCommand { get; }
    public ICommand CreateAccountCommand { get; }
    public ICommand ClearSearchCommand { get; }

    public ManageAccountsViewModel(
        IAuthService authService,
        IAliasService aliasService,
        ISessionService sessionService,
        ISalesService salesService)
    {
        _authService = authService;
        _aliasService = aliasService;
        _sessionService = sessionService;
        _salesService = salesService;

        SelectEditTargetCommand = new Command<UserAccountRow>(OpenEditTarget);
        SaveProfileEditCommand = new Command(async () => await SaveProfileEditAsync());
        CancelEditTargetCommand = new Command(() => EditOriginalUsername = null);

        SelectResetTargetCommand = new Command<UserAccountRow>(row =>
        {
            if (row == null) return;
            SuccessMessage = null;
            StatusErrorMessage = null;
            EditOriginalUsername = null;
            ResetTargetUsername = row.Username;
            AdminResetPassword = string.Empty;
            ScrollToEditorRequested?.Invoke();
        });

        ToggleResetPasswordCommand = new Command(() => HideAdminResetPassword = !HideAdminResetPassword);
        ConfirmAdminResetCommand = new Command(async () => await ConfirmAdminResetAsync());
        CancelAdminResetCommand = new Command(() =>
        {
            ResetTargetUsername = null;
            AdminResetPassword = string.Empty;
        });

        ToggleUserActiveCommand = new Command<UserAccountRow>(async row => await ToggleUserActiveAsync(row));
        CreateAccountCommand = new Command(async () => await CreateAccountAsync());
        ClearSearchCommand = new Command(() => SearchQuery = string.Empty);
    }

    public async Task LoadAsync(bool forceReload = false)
    {
        try
        {
            var sessionUser = await _sessionService.RestoreSessionAsync();
            var liveUser = sessionUser != null ? await _authService.GetUserAsync(sessionUser.Username) ?? sessionUser : null;
            IsAuthorizedAdmin = liveUser?.Role == Role.Admin;
            _actingAdminUsername = IsAuthorizedAdmin ? liveUser!.Username : null;

            if (!IsAuthorizedAdmin)
            {
                _hasLoaded = false;
                _allUsers.Clear();
                Users.Clear();
                Salespeople.Clear();
                AccountsSummary = string.Empty;
                StatusErrorMessage = "Only an Admin can manage user accounts or create Admin logins.";
                return;
            }

            var adminKey = liveUser!.Username.Trim();
            var salesVersion = _salesService.DataVersion;
            var authVersion = _authService.DataVersion;
            if (!forceReload &&
                _hasLoaded &&
                _loadedSalesVersion == salesVersion &&
                _loadedAuthVersion == authVersion &&
                string.Equals(_loadedAdminKey, adminKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            IsBusy = true;

            // Ensure valid workbook-discovered salespeople (SMN...) are registered; ignore any invalid/dummy numeric IDs.
            var workbookCards = await _salesService.GetSalespersonSummariesAsync(new SalesFilter());
            await Task.Run(() =>
            {
                foreach (var card in workbookCards)
                {
                    var validId = Utility.IdGenerator.NormalizeSalespersonId(card.Id);
                    if (!string.IsNullOrEmpty(validId) && _aliasService.GetSalespersonById(validId) == null)
                    {
                        _aliasService.AddSalesperson(new Salesperson
                        {
                            Id = validId,
                            DisplayName = card.DisplayName
                        });
                    }
                }
            });

            var allSalespeople = _aliasService.GetAllSalespeople();
            Salespeople.ReplaceRange(allSalespeople);

            await _authService.EnsureSalespersonAccountsAsync(allSalespeople);

            var allUsers = await _authService.GetAllUsersAsync();
            var actingAdmin = _actingAdminUsername;
            var builtRows = await Task.Run(() =>
            {
                var rows = new List<UserAccountRow>(allUsers.Count);
                foreach (var u in allUsers)
                {
                    var contact = string.Join(" · ", new[] { u.Email, u.Phone }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    var isSelf = !string.IsNullOrWhiteSpace(actingAdmin) &&
                                 u.Username.Equals(actingAdmin, StringComparison.OrdinalIgnoreCase);
                    rows.Add(new UserAccountRow(
                        u.Username,
                        u.DisplayName,
                        u.FullName,
                        u.Role,
                        u.RoleDisplay,
                        u.LinkedSalespersonId,
                        string.IsNullOrWhiteSpace(u.LinkedSalespersonId) ? "All Access" : u.LinkedSalespersonId,
                        u.Email,
                        u.Phone,
                        u.SecurityQuestion,
                        string.IsNullOrWhiteSpace(contact) ? "No contact info" : contact,
                        u.IsActive,
                        CanToggleActive: !isSelf));
                }
                return rows;
            });

            _allUsers.Clear();
            _allUsers.AddRange(builtRows);

            ApplyUserFilter();
            _loadedSalesVersion = _salesService.DataVersion;
            _loadedAuthVersion = _authService.DataVersion;
            _loadedAdminKey = adminKey;
            _hasLoaded = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyUserFilter()
    {
        var query = SearchQuery?.Trim() ?? string.Empty;
        List<UserAccountRow> matches;

        if (string.IsNullOrEmpty(query))
        {
            // By default show only the signed-in admin's own account until searching.
            matches = _allUsers
                .Where(u => !string.IsNullOrWhiteSpace(_actingAdminUsername) &&
                            u.Username.Equals(_actingAdminUsername, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        else
        {
            var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            matches = _allUsers.Where(u =>
                terms.All(term =>
                    u.Username.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    u.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    u.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(u.LinkedSalespersonId) && u.LinkedSalespersonId.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                    u.RoleLabel.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    u.Email.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    u.Phone.Contains(term, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        Users.ReplaceRange(matches);

        AccountsSummary = string.IsNullOrEmpty(query)
            ? $"Your account · {_allUsers.Count} total registered users"
            : $"Showing {Users.Count} of {_allUsers.Count} matching accounts";

        OnPropertyChanged(nameof(ShowAdminSearchHint));
        OnPropertyChanged(nameof(AdminSearchHint));
        OnPropertyChanged(nameof(HasNoAccountsInView));
    }

    private void OpenEditTarget(UserAccountRow? row)
    {
        if (row == null)
            return;

        SuccessMessage = null;
        StatusErrorMessage = null;
        ResetTargetUsername = null;

        EditOriginalUsername = row.Username;
        EditUsername = row.Username;
        EditFullName = !string.IsNullOrWhiteSpace(row.FullName) ? row.FullName : row.DisplayName;
        EditRole = row.Role;
        EditSelectedSalesperson = !string.IsNullOrWhiteSpace(row.LinkedSalespersonId)
            ? Salespeople.FirstOrDefault(s => s.Id.Equals(row.LinkedSalespersonId, StringComparison.OrdinalIgnoreCase))
            : null;
        EditEmail = row.Email;
        EditPhone = row.Phone;
        EditSecurityQuestion = !string.IsNullOrWhiteSpace(row.SecurityQuestion) && SecurityQuestions.Contains(row.SecurityQuestion)
            ? row.SecurityQuestion
            : SecurityQuestions[0];
        EditSecurityAnswer = string.Empty;
        ScrollToEditorRequested?.Invoke();
    }

    private async Task SaveProfileEditAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        if (string.IsNullOrWhiteSpace(EditOriginalUsername))
            return;

        if (!IsAuthorizedAdmin || string.IsNullOrWhiteSpace(_actingAdminUsername))
        {
            StatusErrorMessage = "Only an Admin can edit accounts or assign Admin roles.";
            return;
        }

        IsBusy = true;
        try
        {
            var spId = EditRole == Role.Salesperson ? EditSelectedSalesperson?.Id : null;
            var result = await _authService.AdminUpdateUserProfileAsync(
                EditOriginalUsername,
                EditUsername,
                EditRole,
                spId,
                EditFullName,
                EditEmail,
                EditPhone,
                EditSecurityQuestion,
                string.IsNullOrWhiteSpace(EditSecurityAnswer) ? null : EditSecurityAnswer,
                _actingAdminUsername);

            if (!result.Success)
            {
                StatusErrorMessage = result.ErrorMessage;
                return;
            }

            if (!string.IsNullOrWhiteSpace(spId))
            {
                var sp = _aliasService.GetSalespersonById(spId);
                if (sp != null)
                {
                    sp.DisplayName = EditFullName.Trim();
                    _aliasService.AddSalesperson(sp);
                }
            }

            var currentSession = await _sessionService.RestoreSessionAsync();
            if (currentSession != null &&
                currentSession.Username.Equals(EditOriginalUsername, StringComparison.OrdinalIgnoreCase))
            {
                var updatedSelf = await _authService.GetUserAsync(EditUsername.Trim());
                if (updatedSelf != null)
                {
                    await _sessionService.SaveSessionAsync(updatedSelf);
                    (Shell.Current as AppShell)?.ApplyRole(updatedSelf);
                }
            }

            EditOriginalUsername = null;
            EditSecurityAnswer = string.Empty;
            await LoadAsync();
            SuccessMessage = result.Message ?? "Profile updated.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ConfirmAdminResetAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        if (string.IsNullOrWhiteSpace(ResetTargetUsername))
            return;

        if (!IsAuthorizedAdmin)
        {
            StatusErrorMessage = "Only an Admin can reset user passwords.";
            return;
        }

        if (string.IsNullOrEmpty(AdminResetPassword) || AdminResetPassword.Length < 6)
        {
            StatusErrorMessage = "New password must be at least 6 characters.";
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _authService.ResetPasswordAsync(ResetTargetUsername, AdminResetPassword);
            if (!result.Success)
            {
                StatusErrorMessage = result.ErrorMessage;
                return;
            }

            SuccessMessage = result.Message;
            ResetTargetUsername = null;
            AdminResetPassword = string.Empty;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ToggleUserActiveAsync(UserAccountRow? row)
    {
        if (row == null || !IsAuthorizedAdmin || string.IsNullOrWhiteSpace(_actingAdminUsername))
            return;

        SuccessMessage = null;
        StatusErrorMessage = null;

        var makeActive = !row.IsActive;
        if (!makeActive && Shell.Current != null)
        {
            var confirmed = await Shell.Current.DisplayAlertAsync(
                "Deactivate Account?",
                $"Mark '{row.DisplayName}' (@{row.Username}) as Inactive? They will not be able to sign in, while all their sales, returns, and transactions stay untouched.",
                "Deactivate",
                "Cancel");
            if (!confirmed)
                return;
        }

        IsBusy = true;
        try
        {
            var result = await _authService.SetUserActiveAsync(row.Username, makeActive, _actingAdminUsername);
            if (!result.Success)
            {
                StatusErrorMessage = result.ErrorMessage;
                return;
            }

            await LoadAsync();
            SuccessMessage = result.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CreateAccountAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        if (!IsAuthorizedAdmin || string.IsNullOrWhiteSpace(_actingAdminUsername))
        {
            StatusErrorMessage = "Only an Admin can create new accounts or Admin logins.";
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _authService.CreateOrUpdateUserAsync(
                NewUsername,
                NewRole,
                NewPassword,
                NewRole == Role.Salesperson ? SelectedSalesperson?.Id : null,
                NewFullName,
                NewEmail,
                NewPhone,
                "Default recovery PIN",
                NewRecoveryPin,
                _actingAdminUsername);

            if (!result.Success)
            {
                StatusErrorMessage = result.ErrorMessage;
                return;
            }

            NewUsername = string.Empty;
            NewFullName = string.Empty;
            NewEmail = string.Empty;
            NewPhone = string.Empty;
            NewPassword = string.Empty;
            NewRecoveryPin = string.Empty;
            SelectedSalesperson = null;

            await LoadAsync();
            SuccessMessage = result.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}