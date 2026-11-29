using System.Windows.Input;
using Microsoft.Maui.Controls;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;

namespace LedgerAndroid.Src.ViewModels;

public class LoginViewModel : BaseViewModel
{
    private readonly IAuthService _authService;
    private readonly ISessionService _sessionService;

    private string _username = string.Empty;
    private string _password = string.Empty;
    private bool _hidePassword = true;

    public string Username
    {
        get => _username;
        set => SetProperty(ref _username, value);
    }

    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value))
            {
                if (string.IsNullOrEmpty(value))
                    HidePassword = true;

                OnPropertyChanged(nameof(CanShowPasswordToggle));
            }
        }
    }

    public bool CanShowPasswordToggle => !string.IsNullOrEmpty(Password);

    public string PasswordPlaceholder => "Enter password";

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

    public string PasswordToggleLabel => HidePassword ? "Show" : "Hide";

    public ICommand LoginCommand { get; }
    public ICommand TogglePasswordCommand { get; }
    public ICommand ForgotPasswordCommand { get; }

    public LoginViewModel(
        IAuthService authService,
        ISessionService sessionService)
    {
        _authService = authService;
        _sessionService = sessionService;

        LoginCommand = new Command(async () => await LoginAsync());
        TogglePasswordCommand = new Command(() =>
        {
            if (CanShowPasswordToggle)
                HidePassword = !HidePassword;
        });
        ForgotPasswordCommand = new Command(async () => await Shell.Current.GoToAsync(ForgotPasswordViewModel.Route));
    }

    public Task InitializeAsync()
    {
        ErrorMessage = null;
        Password = string.Empty;
        HidePassword = true;
        OnPropertyChanged(nameof(CanShowPasswordToggle));
        return Task.CompletedTask;
    }

    private async Task LoginAsync()
    {
        if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password))
        {
            ErrorMessage = "Please enter both username and password";
            return;
        }

        IsBusy = true;
        ErrorMessage = null;

        try
        {
            var auth = await _authService.AuthenticateDetailedAsync(Username, Password);
            if (auth.Success && auth.User != null)
            {
                await _sessionService.SaveSessionAsync(auth.User);
                if (Shell.Current is AppShell shell)
                    await shell.NavigateToDashboardAsync(auth.User);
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
}