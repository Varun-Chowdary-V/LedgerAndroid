namespace LedgerAndroid.Src.Utility;

/// <summary>
/// Implemented by pages that intercept system back presses to dismiss in-page panels or steps before navigating away.
/// </summary>
public interface ISystemBackHandler
{
    bool TryHandleSystemBack();
}
