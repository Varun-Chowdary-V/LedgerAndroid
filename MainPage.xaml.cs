using Microsoft.Maui.Controls;

namespace LedgerAndroid;

public partial class MainPage : ContentPage
{
    public MainPage()
    {
        InitializeComponent();
    }

    private void OnGetStartedClicked(object sender, EventArgs e)
    {
        // Navigate to login or dashboard based on session state
        Shell.Current.GoToAsync("//LoginPage");
    }
}