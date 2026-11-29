namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;

public interface ISessionService
{
    Task SaveSessionAsync(User user, CancellationToken ct = default);
    Task<User?> RestoreSessionAsync(CancellationToken ct = default);
    Task ClearSessionAsync(CancellationToken ct = default);
    Task<bool> HasValidSessionAsync(CancellationToken ct = default);
}