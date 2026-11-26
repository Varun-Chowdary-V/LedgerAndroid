using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class ForgotPasswordPage : ContentPage, ISystemBackHandler
{
    public ForgotPasswordPage(ForgotPasswordViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    public bool TryHandleSystemBack()
    {
        if (BindingContext is ForgotPasswordViewModel vm && vm.HasFoundAccount)
        {
            vm.ChangeAccountCommand.Execute(null);
            return true;
        }

        return false;
    }

    protected override bool OnBackButtonPressed()
    {
        return TryHandleSystemBack() || base.OnBackButtonPressed();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await SmoothScrollHelper.AnimateEntranceAsync(RootLayout);
    }
}