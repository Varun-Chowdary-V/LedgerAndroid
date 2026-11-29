namespace LedgerAndroid.Src.Views;

public partial class BillImageViewerModalPage : ContentPage
{
    private readonly byte[] _rawImageBytes;
    private readonly string _fileName;

    public BillImageViewerModalPage(string title, string subtitle, string fileName, byte[] rawImageBytes)
    {
        InitializeComponent();
        _rawImageBytes = rawImageBytes;
        _fileName = string.IsNullOrWhiteSpace(fileName) ? "bill_image.jpg" : fileName;

        TitleLabel.Text = title;
        SubtitleLabel.Text = subtitle;
        FullImage.Source = ImageSource.FromStream(() => new MemoryStream(_rawImageBytes, writable: false));
    }

    private async void OnShareClicked(object? sender, EventArgs e)
    {
        try
        {
            var tempPath = Path.Combine(FileSystem.CacheDirectory, _fileName);
            await File.WriteAllBytesAsync(tempPath, _rawImageBytes);
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = _fileName,
                File = new ShareFile(tempPath)
            });
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Share Failed", ex.Message, "OK");
        }
    }

    private async void OnCloseClicked(object? sender, EventArgs e)
    {
        await Navigation.PopModalAsync();
    }
}
