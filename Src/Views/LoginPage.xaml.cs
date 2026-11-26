using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class LoginPage : ContentPage
{
    public LoginPage(LoginViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is LoginViewModel vm)
            await vm.InitializeAsync();

        LoginContent.Opacity = 0;
        LoginContent.TranslationY = 14;
        BrandLogoImage.Scale = 0.88;

        await Task.WhenAll(
            LoginContent.FadeToAsync(1.0, 280, Easing.CubicOut),
            LoginContent.TranslateToAsync(0, 0, 280, Easing.CubicOut),
            BrandLogoImage.ScaleToAsync(1.0, 320, Easing.SpringOut));
    }

    private void OnUsernameCompleted(object? sender, EventArgs e)
    {
        PasswordEntry.Focus();
    }

    private void OnRememberPasswordTapped(object? sender, TappedEventArgs e)
    {
        if (BindingContext is LoginViewModel vm && !vm.IsBusy)
            vm.RememberPassword = !vm.RememberPassword;
    }
}