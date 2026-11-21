namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;

public interface ICacheService
{
    Task<Workbook?> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(Workbook workbook, CancellationToken ct = default);
    Task<DateTime?> GetLastUpdatedAsync(CancellationToken ct = default);
    Task ClearAsync(CancellationToken ct = default);
}