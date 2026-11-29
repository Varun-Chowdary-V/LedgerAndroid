using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using Microsoft.Maui.Controls;

namespace LedgerAndroid;

public partial class MainPage : ContentPage
{
    private readonly ISessionService _sessionService;
    private readonly IAuthService _authService;

    private bool _attemptedAutoRestore;

    public MainPage(
        ISessionService sessionService,
        IAuthService authService)
    {
        InitializeComponent();
        _sessionService = sessionService;
        _authService = authService;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (!_attemptedAutoRestore)
        {
            _attemptedAutoRestore = true;
            await TryRestoreSessionAsync();
        }
    }

    private async Task TryRestoreSessionAsync()
    {
        SessionStatusLabel.IsVisible = true;
        GetStartedButton.IsVisible = false;

        try
        {
            var sessionUser = await _sessionService.RestoreSessionAsync();
            if (sessionUser == null)
            {
                GetStartedButton.IsVisible = true;
                return;
            }

            var liveUser = await _authService.GetUserAsync(sessionUser.Username) ?? sessionUser;
            if (!liveUser.IsActive)
            {
                await _sessionService.ClearSessionAsync();
                GetStartedButton.IsVisible = true;
                return;
            }

            SessionStatusLabel.Text = "Preparing welcome screen...";
            if (Shell.Current is AppShell shell)
                await shell.NavigateAfterLoginAsync(liveUser);
        }
        finally
        {
            SessionStatusLabel.IsVisible = false;
        }
    }

    private async void OnGetStartedClicked(object? sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("//LoginPage");
    }
}