using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class ProfilePage : ContentPage
{
    private bool _isWideDesktop;

    public ProfilePage(ProfileViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    private void OnPageSizeChanged(object? sender, EventArgs e)
    {
        var width = RootGrid.Width > 0 ? RootGrid.Width : PageScrollView.Width;
        if (width <= 0)
            return;

        bool wide = width >= 900;
        if (_isWideDesktop == wide)
            return;

        _isWideDesktop = wide;
        ResponsiveGridHelper.ConfigureSplitPanels(
            ProfileSplitGrid,
            ProfileSummaryColumn,
            ProfileFormCard,
            wide,
            new GridLength(360),
            GridLength.Star);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is ProfileViewModel vm)
            await vm.LoadProfileAsync();
        await SmoothScrollHelper.AnimateEntranceAsync(RootLayout);
    }
}