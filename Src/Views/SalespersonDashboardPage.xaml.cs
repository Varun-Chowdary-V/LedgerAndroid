using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class SalespersonDashboardPage : ContentPage
{
    public SalespersonDashboardPage(SalespersonDashboardViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is SalespersonDashboardViewModel vm)
        {
            await vm.LoadDataAsync();
        }
    }
}