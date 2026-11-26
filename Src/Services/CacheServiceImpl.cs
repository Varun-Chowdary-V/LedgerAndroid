using System.Text.Json;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;

public class CacheServiceImpl : ICacheService
{
    private readonly string _cacheFilePath;
    private readonly string _timestampFilePath;

    public CacheServiceImpl()
    {
        var appData = FileSystem.AppDataDirectory;
        _cacheFilePath = Path.Combine(appData, Constants.CacheFileName);
        _timestampFilePath = Path.Combine(appData, Constants.LastUpdatedFileName);
    }

    public async Task<Workbook?> LoadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_cacheFilePath))
        {
            Logger.Info("No cached workbook found");
            return null;
        }

        try
        {
            var json = await File.ReadAllTextAsync(_cacheFilePath, ct);
            var workbook = await Task.Run(() => JsonSerializer.Deserialize<Workbook>(json), ct);

            if (workbook != null)
            {
                Logger.Info($"Loaded cached workbook with {workbook.Sales.Count} sales rows");
            }
            return workbook;
        }
        catch (Exception ex)
        {
            Logger.Error( "Failed to load cached workbook",ex);
            return null;
        }
    }

    public async Task SaveAsync(Workbook workbook, CancellationToken ct = default)
    {
        try
        {
            var json = await Task.Run(() => JsonSerializer.Serialize(workbook), ct);
            await File.WriteAllTextAsync(_cacheFilePath, json, ct);
            await SaveTimestampAsync(DateTime.UtcNow);
            Logger.Info($"Saved cached workbook with {workbook.Sales.Count} sales rows");
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to save cached workbook", ex);
        }
    }

    public async Task<DateTime?> GetLastUpdatedAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_timestampFilePath))
            return null;

        try
        {
            var text = await File.ReadAllTextAsync(_timestampFilePath, ct);
            return DateTime.Parse(text.Trim(), null, System.Globalization.DateTimeStyles.RoundtripKind);
        }
        catch
        {
            return null;
        }
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        try
        {
            if (File.Exists(_cacheFilePath))
                File.Delete(_cacheFilePath);

            if (File.Exists(_timestampFilePath))
                File.Delete(_timestampFilePath);

            Logger.Info("Cache cleared");
        }
        catch (Exception ex)
        {
            Logger.Error( "Failed to clear cache",ex);
        }
    }

    private async Task SaveTimestampAsync(DateTime timestamp)
    {
        await File.WriteAllTextAsync(_timestampFilePath, timestamp.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
    }
}