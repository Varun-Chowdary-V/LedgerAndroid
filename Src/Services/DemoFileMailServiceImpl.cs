namespace LedgerAndroid.Src.Services
{
    /// <summary>
    /// Demo-only IMailService. Instead of reading the latest "sales register" email over IMAP,
    /// it returns the sample workbook bundled with the app.
    ///
    /// Setup (.NET MAUI / Android):
    ///   1. Copy "Sri_Indira_Marketing_Sales_Register_Oct-2026.xlsx" to  Resources/Raw/
    ///   2. Its Build Action must be "MauiAsset" (automatic for files in Resources/Raw).
    /// </summary>
    public sealed class DemoFileMailServiceImpl : IMailService
    {
        private const string DefaultAssetName = "Sri_Indira_Marketing_Sales_Register_Oct-2026.xlsx";

        private readonly string _assetName;

        public DemoFileMailServiceImpl(string assetName = DefaultAssetName)
        {
            _assetName = assetName;
        }

        public async Task<Stream?> FetchLatestWorkbookAsync(CancellationToken ct = default)
        {
            try
            {
                // Packaged assets are not real files on Android, so copy into a seekable MemoryStream
                // (same contract as the IMAP implementation: caller gets a stream positioned at 0).
                await using var asset = await FileSystem.OpenAppPackageFileAsync(_assetName);
                var ms = new MemoryStream();
                await asset.CopyToAsync(ms, ct);
                ms.Position = 0;
                return ms;
            }
            catch (FileNotFoundException)
            {
                return null; // mirrors "no matching email / no attachment"
            }
        }

        public Task<bool> TestConnectionAsync(CancellationToken ct = default)
        {
            return Task.FromResult(true);
        }
    }
}
