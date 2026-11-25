using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;
using LedgerAndroid.Src.Views;
using Microsoft.Extensions.DependencyInjection;
using System.Threading.Tasks;

namespace LedgerAndroid;

public partial class AppShell : Shell
{
    private string _userDisplay = string.Empty;
    private string _roleDisplay = string.Empty;

    public string UserDisplay => _userDisplay;
    public string RoleDisplay => _roleDisplay;

    public AppShell()
    {
        InitializeComponent();

        // Pushed (non-root) route used when an admin opens the dashboard "as" a salesperson.
        // Being pushed gives it a back arrow and lets "..": navigate back to the admin dashboard.
        Routing.RegisterRoute(SalespersonDashboardViewModel.ViewAsRoute, typeof(SalespersonDashboardPage));
        Routing.RegisterRoute("DataEntryPage", typeof(DataEntryPage));
        Routing.RegisterRoute(TransactionDetailViewModel.Route, typeof(TransactionDetailPage));

        BindingContext = this;
        ApplyRole(null);

        //// Navigate to MainPage first - delay to ensure Shell is fully initialized
        //Dispatcher.DispatchAsync(async () =>
        //{
        //    await Task.Delay(100);
        //    await GoToAsync("//MainPage");
        //});
    }

    /// <summary>
    /// Shows the hamburger-menu entries that match the signed-in user.
    /// Pass null when signed out (only the Login entry is shown).
    /// </summary>
    public void ApplyRole(User? user)
    {
        SetFlyoutItemIsVisible(MainItem, user is null);
        SetFlyoutItemIsVisible(LoginItem, user is null);
        SetFlyoutItemIsVisible(AdminItem, user?.Role == Role.Admin);
        SetFlyoutItemIsVisible(SalesItem, user?.Role == Role.Salesperson);
        SetFlyoutItemIsVisible(DataEntryItem, user is not null);

        _userDisplay = user?.Username ?? string.Empty;
        _roleDisplay = user is null ? string.Empty : user.Role.ToDisplayString();
        OnPropertyChanged(nameof(UserDisplay));
        OnPropertyChanged(nameof(RoleDisplay));
    }

    private async void OnLogoutClicked(object? sender, EventArgs e)
    {
        FlyoutIsPresented = false;

        var session = IPlatformApplication.Current?.Services.GetService<ISessionService>();
        if (session != null)
            await session.ClearSessionAsync();

        // Navigate to LoginPage first, then reset role menu items
        await GoToAsync("//LoginPage");
        ApplyRole(null);
    }
}
