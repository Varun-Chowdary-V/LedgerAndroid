using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;
#if WINDOWS
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
#endif

namespace LedgerAndroid.Src.Views;

public partial class UploadExcelPage : ContentPage
{
    private bool _isWideDesktop;

    public UploadExcelPage(UploadExcelViewModel viewModel)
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
            UploadSplitGrid,
            ActiveRegisterCard,
            UploadActionCard,
            wide,
            new GridLength(390),
            GridLength.Star);
    }

    private async void OnExcelFileDropped(object? sender, DropEventArgs e)
    {
#if WINDOWS
        if (BindingContext is not UploadExcelViewModel vm)
            return;

        var dataView = e.PlatformArgs?.DragEventArgs?.DataView;
        if (dataView == null || !dataView.Contains(StandardDataFormats.StorageItems))
            return;

        var items = await dataView.GetStorageItemsAsync();
        var file = items.OfType<StorageFile>()
            .FirstOrDefault(f =>
                f.Name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ||
                f.Name.EndsWith(".xlsm", StringComparison.OrdinalIgnoreCase));

        if (file == null)
            return;

        await using var stream = await file.OpenStreamForReadAsync();
        await vm.ImportWorkbookStreamAsync(stream, file.Name);
#else
        await Task.CompletedTask;
#endif
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is UploadExcelViewModel vm)
            await vm.LoadAsync();
        await SmoothScrollHelper.AnimateEntranceAsync(RootLayout);
    }
}
