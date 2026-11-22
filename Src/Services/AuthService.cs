namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;
using System.Security.Cryptography;

public sealed class AuthService : IAuthService
{
    private readonly User[] _users;

    public AuthService(User[] users)
    {
        _users = users ?? Array.Empty<User>();
    }

    public Task<User?> AuthenticateAsync(string username, string password, CancellationToken ct = default)
    {
        var user = _users.FirstOrDefault(u =>
            u.Username.Equals(username, StringComparison.OrdinalIgnoreCase));

        if (user == null)
            return Task.FromResult<User?>(null);

        var isValid = VerifyPassword(password, user.PasswordHash, user.Salt);
        return Task.FromResult(isValid ? user : null);
    }

    public Task<bool> VerifyPasswordAsync(string password, string hash, string salt, CancellationToken ct = default)
    {
        return Task.FromResult(VerifyPassword(password, hash, salt));
    }

    public static string HashPassword(string password, out string salt)
    {
        // Generate a random salt
        salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        // Hash password with salt using PBKDF2
        var hash = HashPasswordWithSalt(password, salt);
        return hash;
    }

    private bool VerifyPassword(string password, string storedHash, string storedSalt)
    {
        var computedHash = HashPasswordWithSalt(password, storedSalt);
        return CryptographicOperations.FixedTimeEquals(
            Convert.FromBase64String(computedHash),
            Convert.FromBase64String(storedHash));
    }

    private static string HashPasswordWithSalt(string password, string salt)
    {
        using var pbkdf2 = new Rfc2898DeriveBytes(password, Convert.FromBase64String(salt), 100_000, HashAlgorithmName.SHA256);
        var hash = pbkdf2.GetBytes(32);
        return Convert.ToBase64String(hash);
    }

}