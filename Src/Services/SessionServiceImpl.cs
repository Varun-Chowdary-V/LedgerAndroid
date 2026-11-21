using System.Text.Json;
using LedgerAndroid.Src.Models;

public sealed class SessionServiceImpl : ISessionService
{
    private const string SessionFile = "session.json";
    private readonly string _sessionPath;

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
            Logger.Info($"Saved session for user: {user.Username}");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to save session");
        }
    }

    public async Task<User?> RestoreSessionAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_sessionPath))
        {
            Logger.Info("No session file found");
            return null;
        }

        try
        {
            var json = await File.ReadAllTextAsync(_sessionPath, ct);
            var user = JsonSerializer.Deserialize<User>(json);
            Logger.Info($"Restored session for user: {user?.Username}");
            return user;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to restore session");
            return null;
        }
    }

    public async Task ClearSessionAsync(CancellationToken ct = default)
    {
        try
        {
            if (File.Exists(_sessionPath))
                File.Delete(_sessionPath);

            Logger.Info("Session cleared");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to clear session");
        }
    }

    public async Task<bool> HasValidSessionAsync(CancellationToken ct = default)
    {
        var user = await RestoreSessionAsync(ct);
        return user != null;
    }
}