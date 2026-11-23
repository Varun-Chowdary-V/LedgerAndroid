using System.Windows.Input;
using Microsoft.Maui.Controls;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Views;

namespace LedgerAndroid.Src.ViewModels;

public class LoginViewModel : BaseViewModel
{
    private string _username = string.Empty;
    private string _password = string.Empty;
    private readonly IAuthService _authService;
    private readonly ISessionService _sessionService;

    public string Username
    {
        get => _username;
        set => SetProperty(ref _username, value);
    }

    public string Password
    {
        get => _password;
        set => SetProperty(ref _password, value);
    }

    public ICommand LoginCommand { get; }

    public LoginViewModel(IAuthService authService, ISessionService sessionService)
    {
        _authService = authService;
        _sessionService = sessionService;
        LoginCommand = new Command(async () => await LoginAsync());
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

        var user = await _authService.AuthenticateAsync(Username, Password);
        IsBusy = false;

        if (user != null)
        {
            await _sessionService.SaveSessionAsync(user);

            // Navigate based on role
            if (user.Role == Role.Admin)
            {
                await Shell.Current.GoToAsync($"//AdminDashboard");
            }
            else
            {
                await Shell.Current.GoToAsync("//SalesDashboard", new Dictionary<string, object> { ["Reset"] = true });
            }

            // Show the hamburger-menu entries for this role AFTER navigation
            (Shell.Current as LedgerAndroid.AppShell)?.ApplyRole(user);
        }
        else
        {
            ErrorMessage = "Invalid username or password";
        }
    }
}