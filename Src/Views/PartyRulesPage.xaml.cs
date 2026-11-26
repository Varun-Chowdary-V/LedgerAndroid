using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class PartyRulesPage : ContentPage
{
    private bool _isWideDesktop;

    public PartyRulesPage(PartyRulesViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    private void OnPageSizeChanged(object? sender, EventArgs e)
    {
        var width = PageScrollView.Width;
        if (width <= 0)
            return;

        bool wide = width >= 980;
        if (_isWideDesktop == wide)
            return;

        _isWideDesktop = wide;
        ResponsiveGridHelper.ConfigureSplitPanels(
            RulesSplitGrid,
            LeftRulesColumn,
            ChainRulesCard,
            wide,
            new GridLength(390),
            GridLength.Star);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is PartyRulesViewModel vm)
            await vm.LoadAsync();
        await SmoothScrollHelper.AnimateEntranceAsync(RootLayout);
    }
}
