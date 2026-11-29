using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class WelcomePage : ContentPage
{
    public WelcomePage(WelcomeViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (BindingContext is WelcomeViewModel viewModel)
        {
            viewModel.ResetForEntry();
            await viewModel.StartAsync();
        }
    }

    protected override bool OnBackButtonPressed() => true;
}
