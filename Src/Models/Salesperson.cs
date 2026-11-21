namespace LedgerAndroid.Src.Models;

public sealed class Salesperson
{
    public string CanonicalName { get; init; } = string.Empty;
    public IReadOnlyList<string> Aliases { get; init; } = Array.Empty<string>();
    public bool IsAdminOnly { get; init; } // GSTIN-only, Vacant, etc. - visible to admin only
}