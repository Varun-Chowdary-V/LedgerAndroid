using System.Text.Json;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;

public sealed class SessionServiceImpl : ISessionService
{
    private const string SessionFile = "session.json";
    private const string SessionUserKey = "ledger_session_user";
    private const string SessionIssuedKey = "ledger_session_issued_utc";
    private const string SavedUsernameKey = "ledger_saved_username";
    private const string SavedPasswordKey = "ledger_saved_password";
    private const string SavePasswordPrefKey = "save_password_enabled";

    private readonly string _sessionPath;

    public bool IsSavePasswordEnabled => Preferences.Default.Get(SavePasswordPrefKey, false);

    public SessionServiceImpl()
    {
        var appData = FileSystem.AppDataDirectory;
        _sessionPath = Path.Combine(appData, SessionFile);
    }

    public async Task SaveSessionAsync(User user, CancellationToken ct = default)
    {
        try
        {
            var json = JsonSerializer.Serialize(user);
            await File.WriteAllTextAsync(_sessionPath, json, ct);

            await SetSecureValueAsync(SessionUserKey, user.Username);
            await SetSecureValueAsync(SessionIssuedKey, DateTime.UtcNow.ToString("O"));
            Logger.Info($"Saved session for user: {user.Username}");
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to save session", ex);
        }
    }

    public async Task<User?> RestoreSessionAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_sessionPath))
            return null;

        try
        {
            var json = await File.ReadAllTextAsync(_sessionPath, ct);
            var user = JsonSerializer.Deserialize<User>(json);
            if (user == null || string.IsNullOrWhiteSpace(user.Username))
                return null;

            var secureUsername = await GetSecureValueAsync(SessionUserKey);
            if (!string.IsNullOrWhiteSpace(secureUsername) &&
                !secureUsername.Equals(user.Username, StringComparison.OrdinalIgnoreCase))
            {
                Logger.Warning("Session token mismatch; clearing stale session");
                await ClearSessionAsync(ct);
                return null;
            }

            return user;
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to restore session", ex);
            return null;
        }
    }

    public async Task ClearSessionAsync(CancellationToken ct = default)
    {
        try
        {
            if (File.Exists(_sessionPath))
                File.Delete(_sessionPath);

            SecureStorage.Default.Remove(SessionUserKey);
            SecureStorage.Default.Remove(SessionIssuedKey);
            Preferences.Default.Remove(SessionUserKey);
            Preferences.Default.Remove(SessionIssuedKey);
            Logger.Info("Session cleared");
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to clear session", ex);
        }

        await Task.CompletedTask;
    }

    public async Task<bool> HasValidSessionAsync(CancellationToken ct = default)
    {
        var user = await RestoreSessionAsync(ct);
        return user != null;
    }

    public async Task SaveCredentialsAsync(string username, string password)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
            return;

        Preferences.Default.Set(SavePasswordPrefKey, true);
        await SetSecureValueAsync(SavedUsernameKey, username.Trim());
        await SetSecureValueAsync(SavedPasswordKey, password);
    }

    public async Task<(string? Username, string? Password)> GetSavedCredentialsAsync()
    {
        if (!IsSavePasswordEnabled)
            return (null, null);

        var username = await GetSecureValueAsync(SavedUsernameKey);
        var password = await GetSecureValueAsync(SavedPasswordKey);
        return (username, password);
    }

    public Task ClearSavedCredentialsAsync()
    {
        Preferences.Default.Set(SavePasswordPrefKey, false);
        try
        {
            SecureStorage.Default.Remove(SavedUsernameKey);
            SecureStorage.Default.Remove(SavedPasswordKey);
            Preferences.Default.Remove(SavedUsernameKey);
            Preferences.Default.Remove(SavedPasswordKey);
        }
        catch (Exception ex)
        {
            Logger.Warning($"Failed to remove saved credentials: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    private static async Task SetSecureValueAsync(string key, string value)
    {
        try
        {
            await SecureStorage.Default.SetAsync(key, value);
        }
        catch (Exception ex)
        {
            Logger.Warning($"SecureStorage write failed for {key}; falling back to preferences: {ex.Message}");
            Preferences.Default.Set(key, value);
        }
    }

    private static async Task<string?> GetSecureValueAsync(string key)
    {
        try
        {
            var value = await SecureStorage.Default.GetAsync(key);
            if (!string.IsNullOrEmpty(value))
                return value;
        }
        catch (Exception ex)
        {
            Logger.Warning($"SecureStorage read failed for {key}: {ex.Message}");
        }

        var fallback = Preferences.Default.Get<string?>(key, null);
        return fallback;
    }
}