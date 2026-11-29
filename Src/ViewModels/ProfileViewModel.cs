using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;

namespace LedgerAndroid.Src.ViewModels;

public sealed class ProfileViewModel : BaseViewModel
{
    public const string Route = "ProfilePage";
    private readonly IAuthService _authService;
    private readonly ISessionService _sessionService;
    private readonly IAliasService _aliasService;

    private string _loadedUsername = string.Empty;
    private long _loadedAuthVersion = -1;
    private string _loadedSessionKey = string.Empty;
    private bool _hasLoadedProfile;
    private string _username = string.Empty;
    private string _fullName = string.Empty;
    private string _email = string.Empty;
    private string _phone = string.Empty;
    private string _roleDisplay = string.Empty;
    private string _linkedSalespersonDisplay = string.Empty;
    private string _initials = "U";
    private string _selectedSecurityQuestion = "Default recovery PIN";
    private string _securityAnswer = string.Empty;
    private bool _isAdmin;
    private bool _hasLinkedSalesperson;
    private string? _successMessage;
    private string? _statusErrorMessage;

    public IReadOnlyList<string> SecurityQuestions { get; } = new[]
    {
        "Default recovery PIN",
        "Branch city",
        "Last 4 digits of ID",
        "Favorite code word"
    };

    public string Username
    {
        get => _username;
        set => SetProperty(ref _username, value);
    }

    public string FullName
    {
        get => _fullName;
        set
        {
            if (SetProperty(ref _fullName, value))
            {
                OnPropertyChanged(nameof(DisplayName));
                UpdateInitials();
            }
        }
    }

    public string Email
    {
        get => _email;
        set => SetProperty(ref _email, value);
    }

    public string Phone
    {
        get => _phone;
        set => SetProperty(ref _phone, value);
    }

    public string RoleDisplay
    {
        get => _roleDisplay;
        private set => SetProperty(ref _roleDisplay, value);
    }

    public string LinkedSalespersonDisplay
    {
        get => _linkedSalespersonDisplay;
        private set => SetProperty(ref _linkedSalespersonDisplay, value);
    }

    public string Initials
    {
        get => _initials;
        private set => SetProperty(ref _initials, value);
    }

    public string DisplayName => !string.IsNullOrWhiteSpace(FullName) ? FullName : Username;

    public string SelectedSecurityQuestion
    {
        get => _selectedSecurityQuestion;
        set => SetProperty(ref _selectedSecurityQuestion, value);
    }

    public string SecurityAnswer
    {
        get => _securityAnswer;
        set => SetProperty(ref _securityAnswer, value);
    }

    public bool IsAdmin
    {
        get => _isAdmin;
        private set => SetProperty(ref _isAdmin, value);
    }

    public bool HasLinkedSalesperson
    {
        get => _hasLinkedSalesperson;
        private set => SetProperty(ref _hasLinkedSalesperson, value);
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

    public ICommand SaveProfileCommand { get; }
    public ICommand OpenResetPasswordCommand { get; }

    public ProfileViewModel(
        IAuthService authService,
        ISessionService sessionService,
        IAliasService aliasService)
    {
        _authService = authService;
        _sessionService = sessionService;
        _aliasService = aliasService;

        SaveProfileCommand = new Command(async () => await SaveProfileAsync());
        OpenResetPasswordCommand = new Command(async () => await Shell.Current.GoToAsync(ResetPasswordViewModel.Route));
    }

    public async Task LoadProfileAsync(bool forceReload = false)
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        try
        {
            var sessionUser = await _sessionService.RestoreSessionAsync();
            if (sessionUser == null)
            {
                _hasLoadedProfile = false;
                StatusErrorMessage = "No active user session.";
                return;
            }

            var authVersion = _authService.DataVersion;
            var sessionKey = sessionUser.Username.Trim();
            if (!forceReload &&
                _hasLoadedProfile &&
                _loadedAuthVersion == authVersion &&
                string.Equals(_loadedSessionKey, sessionKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            IsBusy = true;
            var storedUser = await _authService.GetUserAsync(sessionUser.Username) ?? sessionUser;
            ApplyUserToForm(storedUser);
            _loadedAuthVersion = _authService.DataVersion;
            _loadedSessionKey = storedUser.Username.Trim();
            _hasLoadedProfile = true;
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Failed to load profile: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyUserToForm(User user)
    {
        _loadedUsername = user.Username;
        Username = user.Username;
        FullName = !string.IsNullOrWhiteSpace(user.FullName) ? user.FullName : ResolveDefaultName(user);
        Email = user.Email;
        Phone = user.Phone;
        RoleDisplay = user.RoleDisplay;
        IsAdmin = user.Role == Role.Admin;
        Initials = user.Initials;

        if (!string.IsNullOrWhiteSpace(user.SecurityQuestion) && SecurityQuestions.Contains(user.SecurityQuestion))
            SelectedSecurityQuestion = user.SecurityQuestion;

        SecurityAnswer = string.Empty;

        if (!string.IsNullOrWhiteSpace(user.LinkedSalespersonId))
        {
            var sp = _aliasService.GetSalespersonById(user.LinkedSalespersonId);
            LinkedSalespersonDisplay = sp?.DisplayWithId ?? user.LinkedSalespersonId;
            HasLinkedSalesperson = true;
        }
        else
        {
            LinkedSalespersonDisplay = string.Empty;
            HasLinkedSalesperson = false;
        }
    }

    private string ResolveDefaultName(User user)
    {
        if (!string.IsNullOrWhiteSpace(user.LinkedSalespersonId))
        {
            var sp = _aliasService.GetSalespersonById(user.LinkedSalespersonId);
            if (sp != null && !string.IsNullOrWhiteSpace(sp.DisplayName))
                return sp.DisplayName;
        }
        return user.Username;
    }

    private void UpdateInitials()
    {
        var source = !string.IsNullOrWhiteSpace(FullName) ? FullName : Username;
        if (string.IsNullOrWhiteSpace(source))
        {
            Initials = "U";
            return;
        }

        var parts = source.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Initials = parts.Length >= 2
            ? $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}"
            : (source.Length >= 2 ? source[..2].ToUpperInvariant() : source[..1].ToUpperInvariant());
    }

    private async Task SaveProfileAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;
        IsBusy = true;

        try
        {
            var result = await _authService.UpdateProfileAsync(
                _loadedUsername,
                Username,
                FullName,
                Email,
                Phone,
                SelectedSecurityQuestion,
                string.IsNullOrWhiteSpace(SecurityAnswer) ? null : SecurityAnswer);

            if (!result.Success)
            {
                StatusErrorMessage = result.ErrorMessage;
                return;
            }

            var updatedUser = await _authService.GetUserAsync(Username.Trim());
            if (updatedUser != null)
            {
                _loadedUsername = updatedUser.Username;
                await _sessionService.SaveSessionAsync(updatedUser);

                if (!string.IsNullOrWhiteSpace(updatedUser.LinkedSalespersonId))
                {
                    var existingSp = _aliasService.GetSalespersonById(updatedUser.LinkedSalespersonId);
                    if (existingSp != null)
                    {
                        existingSp.DisplayName = updatedUser.FullName;
                        _aliasService.AddSalesperson(existingSp);
                    }
                }

                (Shell.Current as AppShell)?.ApplyRole(updatedUser);
                ApplyUserToForm(updatedUser);
                _loadedAuthVersion = _authService.DataVersion;
                _loadedSessionKey = updatedUser.Username.Trim();
                _hasLoadedProfile = true;
            }

            SecurityAnswer = string.Empty;
            SuccessMessage = result.Message ?? "Profile saved.";
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Failed to save profile: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}