using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class SettingsPage : ContentPage
{
    private bool _isWideSplit;

    public SettingsPage(SettingsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    private void OnPageSizeChanged(object? sender, EventArgs e) => UpdateSplitLayout();

    private void UpdateSplitLayout()
    {
        var width = RootGrid.Width > 0 ? RootGrid.Width : PageScrollView.Width;
        if (width <= 0)
            return;

        bool isAdmin = BindingContext is SettingsViewModel vm && vm.IsAdmin;
        bool wideSplit = isAdmin && width >= 980;
        if (_isWideSplit == wideSplit)
            return;

        _isWideSplit = wideSplit;
        ResponsiveGridHelper.ConfigureSplitPanels(
            SettingsSplitGrid,
            CentralHubCard,
            RetentionCard,
            wideSplit);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is SettingsViewModel vm)
            await vm.LoadAsync();
        UpdateSplitLayout();
        await SmoothScrollHelper.AnimateEntranceAsync(RootLayout);
    }
}