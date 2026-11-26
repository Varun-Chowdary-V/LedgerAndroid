using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;
#if WINDOWS
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
#endif

namespace LedgerAndroid.Src.Views;

public partial class UploadExcelPage : ContentPage
{
    public UploadExcelPage(UploadExcelViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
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
