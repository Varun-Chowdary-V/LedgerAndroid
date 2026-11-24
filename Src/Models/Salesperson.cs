namespace LedgerAndroid.Src.Models;

public sealed class Salesperson
{
    /// <summary>Unique salesperson code from workbook, e.g. "SMN00001".</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Display name, e.g. "Chodi Sandeep Kumar Dora".</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Alternate raw name strings from the workbook that map to this same ID.</summary>
    public IReadOnlyList<string> Aliases { get; set; } = Array.Empty<string>();

    /// <summary>GSTIN-only, Vacant, etc. - visible to admin only.</summary>
    public bool IsAdminOnly { get; set; }

    /// <summary>Combined ID and Name for display, e.g. "SMN00001 - Chodi Sandeep Kumar Dora".</summary>
    public string DisplayWithId => string.IsNullOrWhiteSpace(DisplayName) ? Id : $"{Id} - {DisplayName}";
}
