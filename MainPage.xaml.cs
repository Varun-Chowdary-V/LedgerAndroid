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
        HeroContainer.Opacity = 0;
        HeroContainer.TranslationY = 16;
        LogoImage.Scale = 0.86;

        await Task.WhenAll(
            HeroContainer.FadeToAsync(1.0, 280, Easing.CubicOut),
            HeroContainer.TranslateToAsync(0, 0, 280, Easing.CubicOut),
            LogoImage.ScaleToAsync(1.0, 320, Easing.SpringOut));

        if (!_attemptedAutoRestore)
        {
            _attemptedAutoRestore = true;
            await TryRestoreSessionAsync();
        }
    }

    private async Task TryRestoreSessionAsync()
    {
        SessionLoadingBar.IsLoading = true;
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

            SessionLoadingBar.LoadingText = "Opening dashboard...";
            if (Shell.Current is AppShell shell)
                await shell.NavigateToDashboardAsync(liveUser);
        }
        finally
        {
            SessionLoadingBar.IsLoading = false;
        }
    }

    private async void OnGetStartedClicked(object? sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("//LoginPage");
    }
}