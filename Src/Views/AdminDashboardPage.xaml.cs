using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class AdminDashboardPage : ContentPage
{
    public AdminDashboardPage(AdminDashboardViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is AdminDashboardViewModel vm)
        {
            await vm.LoadDataAsync();
        }
    }
}