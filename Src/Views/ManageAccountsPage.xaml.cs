using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class ManageAccountsPage : ContentPage, ISystemBackHandler
{
    private bool _isWideDesktop;

    public ManageAccountsPage(ManageAccountsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        viewModel.ScrollToEditorRequested += OnScrollToEditorRequested;
    }

    public bool TryHandleSystemBack()
    {
        if (BindingContext is not ManageAccountsViewModel vm)
            return false;

        if (vm.HasEditTarget)
        {
            vm.CancelEditTargetCommand.Execute(null);
            return true;
        }

        if (vm.HasResetTarget)
        {
            vm.CancelAdminResetCommand.Execute(null);
            return true;
        }

        return false;
    }

    protected override bool OnBackButtonPressed()
    {
        return TryHandleSystemBack() || base.OnBackButtonPressed();
    }

    private void OnPageSizeChanged(object? sender, EventArgs e)
    {
        var width = RootGrid.Width > 0 ? RootGrid.Width : PageScrollView.Width;
        if (width <= 0)
            return;

        bool wide = width >= 980;
        if (_isWideDesktop == wide)
            return;

        _isWideDesktop = wide;
        ResponsiveGridHelper.ConfigureSplitPanels(
            AccountsSplitGrid,
            AccountsDirectoryCard,
            AccountEditorColumn,
            wide,
            GridLength.Star,
            new GridLength(430));
    }

    private async void OnScrollToEditorRequested()
    {
        await Dispatcher.DispatchAsync(async () =>
        {
            if (_isWideDesktop)
                await PageScrollView.ScrollToAsync(0, 0, true);
            else
                await PageScrollView.ScrollToAsync(AccountEditorColumn, ScrollToPosition.Start, true);
        });
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is ManageAccountsViewModel vm)
            await vm.LoadAsync();
        await SmoothScrollHelper.AnimateEntranceAsync(RootLayout);
    }
}