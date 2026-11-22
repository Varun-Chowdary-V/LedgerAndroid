using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class LoginPage : ContentPage
{
    public LoginPage(LoginViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
    
}