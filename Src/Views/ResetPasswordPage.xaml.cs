using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class ResetPasswordPage : ContentPage
{
    public ResetPasswordPage(ResetPasswordViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is ResetPasswordViewModel vm)
            await vm.InitializeAsync();
        await SmoothScrollHelper.AnimateEntranceAsync(RootLayout);
    }
}