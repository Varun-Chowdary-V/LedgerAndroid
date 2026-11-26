using LedgerAndroid.Src.Models;

namespace LedgerAndroid.Src.Services;

public interface IDeviceLockService
{
    bool IsPhoneLockEnabled { get; set; }
    Task<bool> IsDeviceLockAvailableAsync(CancellationToken ct = default);
    Task<OperationResult> AuthenticateAsync(string title, string subtitle, CancellationToken ct = default);
}