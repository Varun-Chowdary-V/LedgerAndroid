using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;
using LedgerAndroid.Src.Views;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerAndroid;

public partial class AppShell : Shell
{
    private static readonly TimeSpan ExitDoublePressWindow = TimeSpan.FromSeconds(2.5);

    private readonly List<string> _tabHistory = new();
    private string _userDisplay = string.Empty;
    private string _roleDisplay = string.Empty;
    private bool _hasSignedInUser;
    private Role? _currentRole;
    private bool _isBackNavigating;
    private DateTime _lastRootBackPressUtc = DateTime.MinValue;

    public string UserDisplay => _userDisplay;
    public string RoleDisplay => _roleDisplay;

    public AppShell()
    {
        InitializeComponent();

        // Pushed (non-root) routes for drill-downs, forms, recovery & account settings.
        Routing.RegisterRoute(SalespersonDashboardViewModel.ViewAsRoute, typeof(SalespersonDashboardPage));
        Routing.RegisterRoute("DataEntryPage", typeof(DataEntryPage));
        Routing.RegisterRoute(TransactionDetailViewModel.Route, typeof(TransactionDetailPage));
        Routing.RegisterRoute(ProfileViewModel.Route, typeof(ProfilePage));
        Routing.RegisterRoute(ResetPasswordViewModel.Route, typeof(ResetPasswordPage));
        Routing.RegisterRoute(ForgotPasswordViewModel.Route, typeof(ForgotPasswordPage));
        Routing.RegisterRoute(SettingsViewModel.Route, typeof(SettingsPage));
        Routing.RegisterRoute(ManageAccountsViewModel.Route, typeof(ManageAccountsPage));
        Routing.RegisterRoute(UploadExcelViewModel.Route, typeof(UploadExcelPage));
        Routing.RegisterRoute(AnalyticsViewModel.Route, typeof(AnalyticsPage));
        Routing.RegisterRoute(PartyRulesViewModel.Route, typeof(PartyRulesPage));

        BindingContext = this;
        SizeChanged += (_, _) => UpdateResponsiveFlyoutBehavior();
        ApplyRole(null);
    }

    private void UpdateResponsiveFlyoutBehavior()
    {
        if (!_hasSignedInUser)
        {
            FlyoutBehavior = FlyoutBehavior.Disabled;
            return;
        }

        // On Windows Desktop wide windows, dock navigation as a persistent left sidebar.
        FlyoutBehavior = DeviceInfo.Current.Idiom == DeviceIdiom.Desktop && (Width <= 0 || Width >= 960)
            ? FlyoutBehavior.Locked
            : FlyoutBehavior.Flyout;
    }

    /// <summary>
    /// Shows the sidebar / hamburger-menu entries that match the signed-in user.
    /// Disables the flyout menu completely while signed out (Main / Login screens).
    /// </summary>
    public void ApplyRole(User? user)
    {
        _hasSignedInUser = user is not null;
        _currentRole = user?.Role;
        UpdateResponsiveFlyoutBehavior();

        SetFlyoutItemIsVisible(MainItem, false);
        SetFlyoutItemIsVisible(LoginItem, false);
        SetFlyoutItemIsVisible(WelcomeItem, false);
        SetFlyoutItemIsVisible(AdminItem, user?.Role == Role.Admin);
        SetFlyoutItemIsVisible(SalesItem, user?.Role == Role.Salesperson);
        SetFlyoutItemIsVisible(AnalyticsItem, user is not null);
        SetFlyoutItemIsVisible(PartyRulesItem, user?.Role == Role.Admin);
        SetFlyoutItemIsVisible(DataEntryItem, user is not null);
        SetFlyoutItemIsVisible(ProfileItem, user is not null);
        SetFlyoutItemIsVisible(ManageAccountsItem, user?.Role == Role.Admin);
        SetFlyoutItemIsVisible(UploadExcelItem, user?.Role == Role.Admin);
        SetFlyoutItemIsVisible(SettingsItem, user?.Role == Role.Admin);
        SetFlyoutItemIsVisible(LogoutMenuItem, user is not null);

        if (user is null)
            FlyoutIsPresented = false;

        _userDisplay = user?.DisplayName ?? string.Empty;
        _roleDisplay = user is null ? string.Empty : user.Role.ToDisplayString();
        OnPropertyChanged(nameof(UserDisplay));
        OnPropertyChanged(nameof(RoleDisplay));
    }

    public async Task NavigateAfterLoginAsync(User user)
    {
        _tabHistory.Clear();
        _lastRootBackPressUtc = DateTime.MinValue;
        ApplyRole(user);
        await GoToAsync("//WelcomePage");
    }

    public async Task NavigateToDashboardAsync(User user)
    {
        _tabHistory.Clear();
        _lastRootBackPressUtc = DateTime.MinValue;
        ApplyRole(user);

        if (user.Role == Role.Admin)
        {
            await GoToAsync("//AdminDashboard");
        }
        else
        {
            await GoToAsync("//SalesDashboard", new Dictionary<string, object> { ["Reset"] = true });
        }
    }

    public void ResetExitPrompt()
    {
        _lastRootBackPressUtc = DateTime.MinValue;
    }

    protected override void OnNavigated(ShellNavigatedEventArgs args)
    {
        base.OnNavigated(args);

        var location = NormalizeRootRoute(args.Current?.Location?.OriginalString);
        if (string.IsNullOrEmpty(location))
            return;

        if (location is "//MainPage" or "//LoginPage" or "//WelcomePage")
        {
            _tabHistory.Clear();
            _tabHistory.Add(location);
            _isBackNavigating = false;
            return;
        }

        // Only push root tab destinations (pushed stack pages are already tracked by Shell's NavigationStack).
        if (IsRootTabRoute(location) && !_isBackNavigating)
        {
            if (_tabHistory.Count == 0 || !_tabHistory[^1].Equals(location, StringComparison.OrdinalIgnoreCase))
                _tabHistory.Add(location);
        }

        _isBackNavigating = false;
    }

    protected override bool OnBackButtonPressed()
    {
        return HandleSystemBack();
    }

    /// <summary>
    /// Handles Android/system back button or gesture consistently as in-app back navigation
    /// instead of closing the app from inner screens or menu tabs.
    /// </summary>
    public bool HandleSystemBack()
    {
        if (FlyoutBehavior == FlyoutBehavior.Flyout && FlyoutIsPresented)
        {
            FlyoutIsPresented = false;
            return true;
        }

        var modalCount = Math.Max(
            Navigation?.ModalStack?.Count ?? 0,
            CurrentPage?.Navigation?.ModalStack?.Count ?? 0);
        if (modalCount > 0)
        {
            Dispatcher.Dispatch(async () =>
            {
                try
                {
                    if (Navigation?.ModalStack?.Count > 0)
                        await Navigation.PopModalAsync();
                    else if (CurrentPage?.Navigation?.ModalStack?.Count > 0)
                        await CurrentPage.Navigation.PopModalAsync();
                }
                catch (Exception ex)
                {
                    Logger.Warning($"Back modal pop error: {ex.Message}");
                }
            });
            return true;
        }

        if (CurrentPage is ISystemBackHandler pageBackHandler && pageBackHandler.TryHandleSystemBack())
            return true;

        var pushedStackCount = Math.Max(
            Navigation?.NavigationStack?.Count ?? 0,
            CurrentPage?.Navigation?.NavigationStack?.Count ?? 0);
        if (pushedStackCount > 1)
        {
            Dispatcher.Dispatch(async () =>
            {
                try
                {
                    await GoToAsync("..");
                }
                catch (Exception ex)
                {
                    Logger.Warning($"Back navigation pop error: {ex.Message}");
                }
            });
            return true;
        }

        // Handle back navigation between Flyout root tabs (Data Entry, Edit Profile, User Accounts, Settings).
        var currentRoot = NormalizeRootRoute(CurrentState?.Location?.OriginalString);
        if (currentRoot == "//WelcomePage")
            return true;

        if (_hasSignedInUser && IsSecondarySignedInTab(currentRoot))
        {
            string? previousRoute = null;
            if (_tabHistory.Count > 0 && _tabHistory[^1].Equals(currentRoot, StringComparison.OrdinalIgnoreCase))
                _tabHistory.RemoveAt(_tabHistory.Count - 1);

            if (_tabHistory.Count > 0)
            {
                previousRoute = _tabHistory[^1];
                if (previousRoute.Equals("//LoginPage", StringComparison.OrdinalIgnoreCase) ||
                    previousRoute.Equals("//MainPage", StringComparison.OrdinalIgnoreCase))
                {
                    previousRoute = null;
                }
            }

            previousRoute ??= _currentRole == Role.Admin ? "//AdminDashboard" : "//SalesDashboard";

            _isBackNavigating = true;
            Dispatcher.Dispatch(async () =>
            {
                try
                {
                    await GoToAsync(previousRoute);
                }
                catch (Exception ex)
                {
                    _isBackNavigating = false;
                    Logger.Warning($"Back tab navigation error: {ex.Message}");
                }
            });
            return true;
        }

        // At true root screen (Dashboard, Login, or Landing): require two back presses within 2.5s to exit.
        var now = DateTime.UtcNow;
        if (now - _lastRootBackPressUtc > ExitDoublePressWindow)
        {
            _lastRootBackPressUtc = now;
            ShowExitHint();
            return true;
        }

        return false;
    }

    private static string NormalizeRootRoute(string? rawRoute)
    {
        if (string.IsNullOrWhiteSpace(rawRoute))
            return string.Empty;

        var route = rawRoute.Split('?', '#')[0].TrimEnd('/');
        if (!route.StartsWith("//", StringComparison.Ordinal))
            return route;

        var slashAfterRoot = route.IndexOf('/', 2);
        return slashAfterRoot > 0 ? route[..slashAfterRoot] : route;
    }

    private static bool IsRootTabRoute(string route) =>
        route is "//MainPage" or "//LoginPage" or "//WelcomePage" or "//AdminDashboard" or "//SalesDashboard"
            or "//AnalyticsTab" or "//PartyRulesTab"
            or "//DataEntryTab" or "//ProfileTab" or "//ManageAccountsTab" or "//UploadExcelTab" or "//SettingsTab";

    private static bool IsSecondarySignedInTab(string route) =>
        route is "//AnalyticsTab" or "//PartyRulesTab"
            or "//DataEntryTab" or "//ProfileTab" or "//ManageAccountsTab" or "//UploadExcelTab" or "//SettingsTab";

    private static void ShowExitHint()
    {
#if ANDROID
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var ctx = Platform.CurrentActivity ?? Android.App.Application.Context;
            if (ctx != null)
                Android.Widget.Toast.MakeText(ctx, "Press back again to exit", Android.Widget.ToastLength.Short)?.Show();
        });
#endif
    }

    private async void OnFlyoutProfileTapped(object? sender, TappedEventArgs e)
    {
        if (!_hasSignedInUser)
            return;

        if (FlyoutBehavior == FlyoutBehavior.Flyout)
            FlyoutIsPresented = false;
        await GoToAsync("//ProfileTab");
    }

    private async void OnLogoutClicked(object? sender, EventArgs e)
    {
        if (FlyoutBehavior == FlyoutBehavior.Flyout)
            FlyoutIsPresented = false;

        var preload = IPlatformApplication.Current?.Services.GetService<IDashboardPreloadService>();
        preload?.Invalidate();

        var session = IPlatformApplication.Current?.Services.GetService<ISessionService>();
        if (session != null)
            await session.ClearSessionAsync();

        _tabHistory.Clear();
        // Navigate to LoginPage first, then reset role menu items
        await GoToAsync("//LoginPage");
        ApplyRole(null);
    }
}