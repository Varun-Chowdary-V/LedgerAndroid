using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class DataEntryPage : ContentPage
{
    public DataEntryPage(DataEntryViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is DataEntryViewModel vm)
        {
            await vm.LoadLookupsAsync();
        }
    }
}
