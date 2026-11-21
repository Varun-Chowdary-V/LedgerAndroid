namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;

public interface IAuthService
{
    Task<User?> AuthenticateAsync(string username, string password, CancellationToken ct = default);
    Task<bool> VerifyPasswordAsync(string password, string hash, string salt, CancellationToken ct = default);
    string HashPassword(string password, out string salt);
}