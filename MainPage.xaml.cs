using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using Microsoft.Maui.Controls;

namespace LedgerAndroid;

public partial class MainPage : ContentPage
{
    private readonly ISessionService _sessionService;
    private readonly IAuthService _authService;
    private readonly IDeviceLockService _deviceLockService;

    private User? _pendingSessionUser;
    private bool _attemptedAutoRestore;

    public MainPage(
        ISessionService sessionService,
        IAuthService authService,
        IDeviceLockService deviceLockService)
    {
        InitializeComponent();
        _sessionService = sessionService;
        _authService = authService;
        _deviceLockService = deviceLockService;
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
        LockGatePanel.IsVisible = false;
        LockErrorLabel.IsVisible = false;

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
                await _sessionService.ClearSavedCredentialsAsync();
                GetStartedButton.IsVisible = true;
                return;
            }
            _pendingSessionUser = liveUser;

            var lockEnabled = _deviceLockService.IsPhoneLockEnabled;
            var lockAvailable = lockEnabled && await _deviceLockService.IsDeviceLockAvailableAsync();

            if (lockAvailable)
            {
                SessionLoadingBar.IsLoading = false;
                UnlockButton.Text = $"Unlock as {liveUser.DisplayName}";
                LockGatePanel.IsVisible = true;
                await Task.Delay(150);
                await PromptAndUnlockAsync();
                return;
            }

            SessionLoadingBar.LoadingText = "Opening dashboard...";
            await OpenDashboardAsync(liveUser);
        }
        finally
        {
            SessionLoadingBar.IsLoading = false;
        }
    }

    private async Task PromptAndUnlockAsync()
    {
        if (_pendingSessionUser == null)
            return;

        LockErrorLabel.IsVisible = false;
        var auth = await _deviceLockService.AuthenticateAsync(
            "Unlock Sri Indira Marketing",
            $"Verify phone lock for {_pendingSessionUser.DisplayName}");

        if (auth.Success)
        {
            SessionLoadingBar.LoadingText = "Opening dashboard...";
            SessionLoadingBar.IsLoading = true;
            try
            {
                await OpenDashboardAsync(_pendingSessionUser);
            }
            finally
            {
                SessionLoadingBar.IsLoading = false;
            }
        }
        else
        {
            LockErrorLabel.Text = auth.ErrorMessage;
            LockErrorLabel.IsVisible = !string.IsNullOrWhiteSpace(auth.ErrorMessage);
        }
    }

    private async Task OpenDashboardAsync(User user)
    {
        if (Shell.Current is AppShell shell)
            await shell.NavigateToDashboardAsync(user);
    }

    private async void OnUnlockClicked(object sender, EventArgs e)
    {
        await PromptAndUnlockAsync();
    }

    private async void OnSwitchAccountClicked(object sender, EventArgs e)
    {
        _pendingSessionUser = null;
        await Shell.Current.GoToAsync("//LoginPage");
    }

    private async void OnGetStartedClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("//LoginPage");
    }
}