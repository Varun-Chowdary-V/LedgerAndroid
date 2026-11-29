using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;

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
            // Prefer the most recent admin-uploaded Excel file if one has been saved on device.
            var uploadedPath = Path.Combine(FileSystem.AppDataDirectory, Constants.UploadedWorkbookFileName);
            if (File.Exists(uploadedPath))
            {
                try
                {
                    var bytes = await File.ReadAllBytesAsync(uploadedPath, ct);
                    if (bytes.Length > 0)
                        return new MemoryStream(bytes);
                }
                catch (Exception ex)
                {
                    Logger.Warning($"Failed reading uploaded workbook at {uploadedPath} ({ex.Message}), falling back to bundled asset...");
                }
            }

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
            catch (Exception ex)
            {
                Logger.Warning($"FileSystem.OpenAppPackageFileAsync failed ({ex.Message}), trying local file fallbacks...");
            }

            // Fallback candidate paths for local development / testing / Windows
            var candidatePaths = new[]
            {
                Path.Combine(AppContext.BaseDirectory, _assetName),
                Path.Combine(AppContext.BaseDirectory, "Resources", "Raw", _assetName),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, _assetName),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "Raw", _assetName),
                @"c:\Users\21bq1\Documents\LedgerAndroid\App\Resources\Raw\" + _assetName,
                @"c:\Users\21bq1\Documents\LedgerAndroid\Sri Indira Marketing Sales Register Oct-2026.xlsx"
            };

            foreach (var path in candidatePaths)
            {
                if (File.Exists(path))
                {
                    try
                    {
                        var bytes = await File.ReadAllBytesAsync(path, ct);
                        return new MemoryStream(bytes);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warning($"Failed reading fallback file at {path}: {ex.Message}");
                    }
                }
            }

            return null;
        }

        public Task<bool> TestConnectionAsync(CancellationToken ct = default)
        {
            return Task.FromResult(true);
        }

        public Task<OperationResult> SendVerificationCodeAsync(string toEmail, string recipientName, string code, CancellationToken ct = default)
            => Task.FromResult(OperationResult.Fail("Central Hub is not configured. Connect Central Hub in Settings to send verification codes."));
    }
}
