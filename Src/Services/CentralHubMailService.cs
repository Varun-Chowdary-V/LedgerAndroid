using LedgerAndroid.Src.Models;

namespace LedgerAndroid.Src.Services;

/// <summary>
/// Unified IMailService backed by the centralized Google Drive + Apps Script Hub when configured,
/// falling back cleanly to local uploaded/bundled Excel assets.
/// </summary>
public sealed class CentralHubMailService : IMailService
{
    private readonly ICloudHubService _cloudHub;
    private readonly DemoFileMailServiceImpl _localFallback = new();

    public CentralHubMailService(ICloudHubService cloudHub)
    {
        _cloudHub = cloudHub;
    }

    public async Task<Stream?> FetchLatestWorkbookAsync(CancellationToken ct = default)
    {
        if (_cloudHub.IsConfigured)
        {
            using var fetch = await _cloudHub.FetchLatestWorkbookAsync(knownVersion: null, ct);
            if (fetch.Success && fetch.WorkbookStream != null)
            {
                var ms = new MemoryStream(fetch.WorkbookStream.ToArray());
                ms.Position = 0;
                return ms;
            }

            if (!fetch.Success)
                throw new InvalidOperationException(fetch.ErrorMessage ?? "Failed to fetch workbook from Central Hub.");
        }

        return await _localFallback.FetchLatestWorkbookAsync(ct);
    }

    public async Task<bool> TestConnectionAsync(CancellationToken ct = default)
    {
        if (_cloudHub.IsConfigured)
        {
            var ping = await _cloudHub.TestConnectionAsync(ct);
            return ping.Success;
        }

        return await _localFallback.TestConnectionAsync(ct);
    }

    public Task<OperationResult> SendVerificationCodeAsync(
        string toEmail,
        string recipientName,
        string code,
        CancellationToken ct = default)
    {
        if (_cloudHub.IsConfigured)
            return _cloudHub.SendVerificationCodeAsync(toEmail, recipientName, code, ct);

        return Task.FromResult(OperationResult.Fail(
            "Central Hub is not configured. Ask an Admin to connect Central Hub in Settings to send verification codes."));
    }
}
