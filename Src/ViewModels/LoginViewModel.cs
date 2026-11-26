using System.Windows.Input;
using Microsoft.Maui.Controls;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;

namespace LedgerAndroid.Src.ViewModels;

public class LoginViewModel : BaseViewModel
{
    private readonly IAuthService _authService;
    private readonly ISessionService _sessionService;
    private readonly IDeviceLockService _deviceLockService;

    private string _username = string.Empty;
    private string _password = string.Empty;
    private string? _savedUsername;
    private string? _savedPassword;
    private bool _userTypedPassword;
    private bool _hidePassword = true;
    private bool _rememberPassword;
    private bool _canUsePhoneLock;

    public string Username
    {
        get => _username;
        set
        {
            if (SetProperty(ref _username, value))
            {
                OnPropertyChanged(nameof(HasSavedPasswordForUser));
                OnPropertyChanged(nameof(PasswordPlaceholder));
            }
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value))
            {
                _userTypedPassword = !string.IsNullOrEmpty(value);
                if (!_userTypedPassword)
                    HidePassword = true;

                OnPropertyChanged(nameof(CanShowPasswordToggle));
                OnPropertyChanged(nameof(HasSavedPasswordForUser));
                OnPropertyChanged(nameof(PasswordPlaceholder));
            }
        }
    }

    public bool HasSavedPasswordForUser =>
        !string.IsNullOrEmpty(_savedPassword) &&
        !string.IsNullOrWhiteSpace(_savedUsername) &&
        !string.IsNullOrWhiteSpace(Username) &&
        Username.Trim().Equals(_savedUsername.Trim(), StringComparison.OrdinalIgnoreCase) &&
        string.IsNullOrEmpty(Password);

    public bool CanShowPasswordToggle => _userTypedPassword && !string.IsNullOrEmpty(Password);

    public string PasswordPlaceholder => HasSavedPasswordForUser
        ? "Saved password active (tap Sign In or type)"
        : "Enter password";

    public bool HidePassword
    {
        get => _hidePassword;
        private set
        {
            var normalized = !CanShowPasswordToggle || value;
            if (SetProperty(ref _hidePassword, normalized))
                OnPropertyChanged(nameof(PasswordToggleLabel));
        }
    }

    public bool RememberPassword
    {
        get => _rememberPassword;
        set => SetProperty(ref _rememberPassword, value);
    }

    public bool CanUsePhoneLock
    {
        get => _canUsePhoneLock;
        private set => SetProperty(ref _canUsePhoneLock, value);
    }

    public string PasswordToggleLabel => HidePassword ? "Show" : "Hide";

    public ICommand LoginCommand { get; }
    public ICommand TogglePasswordCommand { get; }
    public ICommand UnlockWithPhoneLockCommand { get; }
    public ICommand ForgotPasswordCommand { get; }

    public LoginViewModel(
        IAuthService authService,
        ISessionService sessionService,
        IDeviceLockService deviceLockService)
    {
        _authService = authService;
        _sessionService = sessionService;
        _deviceLockService = deviceLockService;

        LoginCommand = new Command(async () => await LoginAsync());
        TogglePasswordCommand = new Command(() =>
        {
            if (CanShowPasswordToggle)
                HidePassword = !HidePassword;
        });
        UnlockWithPhoneLockCommand = new Command(async () => await SignInWithPhoneLockAsync());
        ForgotPasswordCommand = new Command(async () => await Shell.Current.GoToAsync(ForgotPasswordViewModel.Route));
    }

    public async Task InitializeAsync()
    {
        ErrorMessage = null;
        RememberPassword = _sessionService.IsSavePasswordEnabled;

        var (savedUser, savedPass) = await _sessionService.GetSavedCredentialsAsync();
        _savedUsername = savedUser;
        _savedPassword = savedPass;

        // Never pre-fill a saved password into the visible input box; keep it hidden unless typed.
        Password = string.Empty;
        _userTypedPassword = false;
        HidePassword = true;

        if (!string.IsNullOrWhiteSpace(savedUser) && !string.IsNullOrEmpty(savedPass))
            Username = savedUser;

        OnPropertyChanged(nameof(CanShowPasswordToggle));
        OnPropertyChanged(nameof(HasSavedPasswordForUser));
        OnPropertyChanged(nameof(PasswordPlaceholder));

        var deviceLockReady = await _deviceLockService.IsDeviceLockAvailableAsync();
        var hasSavedCreds = !string.IsNullOrWhiteSpace(savedUser) && !string.IsNullOrEmpty(savedPass);
        var hasSession = await _sessionService.HasValidSessionAsync();
        CanUsePhoneLock = deviceLockReady && (hasSavedCreds || hasSession);
    }

    private async Task LoginAsync()
    {
        var effectivePassword = !string.IsNullOrEmpty(Password)
            ? Password
            : (HasSavedPasswordForUser ? _savedPassword ?? string.Empty : string.Empty);

        if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(effectivePassword))
        {
            ErrorMessage = "Please enter both username and password";
            return;
        }

        IsBusy = true;
        ErrorMessage = null;

        try
        {
            var auth = await _authService.AuthenticateDetailedAsync(Username, effectivePassword);
            if (auth.Success && auth.User != null)
            {
                if (RememberPassword)
                    await _sessionService.SaveCredentialsAsync(Username, effectivePassword);
                else
                    await _sessionService.ClearSavedCredentialsAsync();

                await CompleteSignInAsync(auth.User);
            }
            else
            {
                ErrorMessage = auth.ErrorMessage ?? "Invalid username or password";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SignInWithPhoneLockAsync()
    {
        ErrorMessage = null;
        var authResult = await _deviceLockService.AuthenticateAsync(
            "Sign in with Phone Lock",
            "Verify your device lock to continue");

        if (!authResult.Success)
        {
            ErrorMessage = authResult.ErrorMessage;
            return;
        }

        IsBusy = true;
        try
        {
            User? verifiedUser = null;

            var (savedUser, savedPass) = await _sessionService.GetSavedCredentialsAsync();
            if (!string.IsNullOrWhiteSpace(savedUser) && !string.IsNullOrEmpty(savedPass))
            {
                var auth = await _authService.AuthenticateDetailedAsync(savedUser, savedPass);
                if (!auth.Success && !string.IsNullOrWhiteSpace(auth.ErrorMessage) && auth.ErrorMessage.Contains("inactive", StringComparison.OrdinalIgnoreCase))
                {
                    ErrorMessage = auth.ErrorMessage;
                    return;
                }
                verifiedUser = auth.User;
            }

            if (verifiedUser == null)
            {
                var sessionUser = await _sessionService.RestoreSessionAsync();
                if (sessionUser != null)
                {
                    var live = await _authService.GetUserAsync(sessionUser.Username) ?? sessionUser;
                    if (!live.IsActive)
                    {
                        await _sessionService.ClearSessionAsync();
                        ErrorMessage = "Your account has been deactivated by Admin and cannot sign in.";
                        return;
                    }
                    verifiedUser = live;
                }
            }

            if (verifiedUser == null)
            {
                ErrorMessage = "No saved credentials available. Sign in once with password and Save Password checked.";
                return;
            }

            await CompleteSignInAsync(verifiedUser);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CompleteSignInAsync(User user)
    {
        await _sessionService.SaveSessionAsync(user);
        if (Shell.Current is AppShell shell)
            await shell.NavigateToDashboardAsync(user);
    }
}