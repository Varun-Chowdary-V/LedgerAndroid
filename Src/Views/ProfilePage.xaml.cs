using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class ProfilePage : ContentPage
{
    public ProfilePage(ProfileViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is ProfileViewModel vm)
            await vm.LoadProfileAsync();
        await SmoothScrollHelper.AnimateEntranceAsync(RootLayout);
    }
}