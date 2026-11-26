namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;

public interface ISessionService
{
    bool IsSavePasswordEnabled { get; }
    Task SaveSessionAsync(User user, CancellationToken ct = default);
    Task<User?> RestoreSessionAsync(CancellationToken ct = default);
    Task ClearSessionAsync(CancellationToken ct = default);
    Task<bool> HasValidSessionAsync(CancellationToken ct = default);
    Task SaveCredentialsAsync(string username, string password);
    Task<(string? Username, string? Password)> GetSavedCredentialsAsync();
    Task ClearSavedCredentialsAsync();
}