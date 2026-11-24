namespace LedgerAndroid.Src.Utility;

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Generates deterministic, stable IDs for entities based on their natural identifiers.
/// </summary>
public static class IdGenerator
{
    private static readonly Regex TrailingCalculationRegex = new(@"\s*\([0-9\.\+\-\=\*\/\s]+\)\s*$", RegexOptions.Compiled);
    private static readonly Regex SalespersonIdRegex = new(@"(SMN\d+|SMM\w+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Cleans a party name by removing trailing arithmetic expressions commonly found in Excel cells.</summary>
    public static string CleanPartyName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return string.Empty;

        var cleaned = TrailingCalculationRegex.Replace(rawName.Trim(), "").Trim();
        return cleaned;
    }

    /// <summary>Generates a deterministic party ID (e.g. "PTY3A8F12C0") from a party name.</summary>
    public static string GeneratePartyId(string? partyName)
    {
        var cleaned = CleanPartyName(partyName);
        if (string.IsNullOrWhiteSpace(cleaned))
            return string.Empty;

        var normalized = cleaned.ToUpperInvariant();
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        var hex = Convert.ToHexString(hashBytes, 0, 4);
        return $"PTY{hex}";
    }

    /// <summary>Extracts a salesperson ID code (e.g. "SMN00004", "SMMSSAPP") from a raw string if present.</summary>
    public static string ExtractSalespersonId(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
            return string.Empty;

        var match = SalespersonIdRegex.Match(rawText);
        return match.Success ? match.Value.ToUpperInvariant() : string.Empty;
    }
}
