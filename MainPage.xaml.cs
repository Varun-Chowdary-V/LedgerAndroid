using Microsoft.Maui.Controls;

namespace LedgerAndroid;

public partial class MainPage : ContentPage
{
    public MainPage()
    {
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        HeroContainer.Opacity = 0;
        HeroContainer.TranslationY = 16;
        LogoImage.Scale = 0.86;

        await Task.WhenAll(
            HeroContainer.FadeToAsync(1.0, 320, Easing.CubicOut),
            HeroContainer.TranslateToAsync(0, 0, 320, Easing.CubicOut),
            LogoImage.ScaleToAsync(1.0, 360, Easing.SpringOut));
    }

    private async void OnGetStartedClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("//LoginPage");
    }
}