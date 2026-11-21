namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;

public interface IMailService
{
    Task<Stream?> FetchLatestWorkbookAsync(CancellationToken ct = default);
    Task<bool> TestConnectionAsync(CancellationToken ct = default);
}