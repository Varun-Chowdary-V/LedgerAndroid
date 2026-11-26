using System.Text.RegularExpressions;

namespace LedgerAndroid.Src.Utility;

public sealed record PartyNameParts(
    string GroupKey,
    string GroupDisplayName,
    string LocationKey,
    string LocationDisplay);

/// <summary>
/// Splits multi-branch retail party names (e.g. "Ratnadeep Retail Pvt Limited - Kavuri Hills",
/// "Vijetha Super Market Pvt Ltd - Durgam Cheruvu") into canonical chain group + branch location
/// so rules can apply across all locations regardless of branch spelling variations.
/// </summary>
public static class PartyNameParser
{
    private static readonly Regex MultiSpaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex CorporateTokensRegex = new(
        @"\b(retail|super\s*markets?|supermarket|s/m|private|pvt\.?|limited|ltd\.?|enterprises?|enterprise|food\s*plaza|food\s*palaza|farm\s*fresh|e-?commerce)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly (Regex Pattern, string GroupKey, string DisplayName)[] CanonicalChains =
    {
        (new Regex(@"^\s*ratnadeep\b", RegexOptions.Compiled | RegexOptions.IgnoreCase), "RATNADEEP", "Ratnadeep"),
        (new Regex(@"^\s*vijeth?a\b", RegexOptions.Compiled | RegexOptions.IgnoreCase), "VIJETHA", "Vijetha"),
        (new Regex(@"^\s*more\s+(?:retail|pos|super)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase), "MORE RETAIL", "More Retail"),
        (new Regex(@"^\s*avenue\s*super\s*mark?e?t?s?|\bd\s*mart\b", RegexOptions.Compiled | RegexOptions.IgnoreCase), "AVENUE SUPERMARTS (DMART)", "Avenue Supermarts (DMart)"),
        (new Regex(@"^\s*kpn\b", RegexOptions.Compiled | RegexOptions.IgnoreCase), "KPN FARM FRESH", "KPN Farm Fresh"),
        (new Regex(@"^\s*ghansha?yam\b", RegexOptions.Compiled | RegexOptions.IgnoreCase), "GHANSHYAM SUPER MARKET", "Ghanshyam Super Market"),
        (new Regex(@"^\s*anita(?:\s+enterprises?)?\b", RegexOptions.Compiled | RegexOptions.IgnoreCase), "ANITA ENTERPRISE", "Anita Enterprise"),
        (new Regex(@"^\s*q-?mart\b", RegexOptions.Compiled | RegexOptions.IgnoreCase), "Q-MART", "Q-Mart Retail"),
        (new Regex(@"^\s*amaz[oa][nm]\b|^\s*amozan\b", RegexOptions.Compiled | RegexOptions.IgnoreCase), "AMAZON", "Amazon")
    };

    public static PartyNameParts Parse(string? rawPartyName)
    {
        var cleaned = NormalizeSpaces(IdGenerator.CleanPartyName(rawPartyName));
        if (string.IsNullOrWhiteSpace(cleaned))
            return new PartyNameParts(string.Empty, "Unknown Party", string.Empty, "General");

        foreach (var chain in CanonicalChains)
        {
            if (chain.Pattern.IsMatch(cleaned))
            {
                var location = ExtractLocationFromRemainder(cleaned, chain.Pattern);
                var locKey = BuildLocationKey(chain.GroupKey, location);
                return new PartyNameParts(chain.GroupKey, chain.DisplayName, locKey, location);
            }
        }

        // Generic "Party Name - Location" splitter (requires meaningful left segment).
        var dashIdx = FindBranchSeparatorIndex(cleaned);
        if (dashIdx >= 4 && dashIdx < cleaned.Length - 1)
        {
            var rawGroup = cleaned[..dashIdx].Trim();
            var rawLocation = cleaned[(dashIdx + 1)..].Trim().TrimStart('-').Trim();
            var strippedGroup = StripTrailingCorporateWords(rawGroup);
            var groupDisplay = string.IsNullOrWhiteSpace(strippedGroup) ? rawGroup : strippedGroup;
            var groupKey = groupDisplay.ToUpperInvariant();
            var locDisplay = string.IsNullOrWhiteSpace(rawLocation) ? "Main Branch" : rawLocation;
            return new PartyNameParts(groupKey, groupDisplay, BuildLocationKey(groupKey, locDisplay), locDisplay);
        }

        var singleDisplay = StripTrailingCorporateWords(cleaned);
        if (string.IsNullOrWhiteSpace(singleDisplay))
            singleDisplay = cleaned;

        var singleKey = singleDisplay.ToUpperInvariant();
        return new PartyNameParts(singleKey, singleDisplay, BuildLocationKey(singleKey, "Main Branch"), "Main Branch");
    }

    public static string BuildLocationKey(string groupKey, string locationDisplay)
    {
        var g = string.IsNullOrWhiteSpace(groupKey) ? "UNKNOWN" : groupKey.Trim().ToUpperInvariant();
        var l = NormalizeSpaces(locationDisplay).Trim('-', ' ', '.').ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(l))
            l = "MAIN BRANCH";
        return $"{g}::{l}";
    }

    private static string ExtractLocationFromRemainder(string full, Regex matchedPrefix)
    {
        var idx = full.IndexOf('-', StringComparison.Ordinal);
        string tail;
        if (idx >= 3 && idx < full.Length - 1)
        {
            tail = full[(idx + 1)..];
        }
        else
        {
            tail = matchedPrefix.Replace(full, string.Empty, 1);
            tail = CorporateTokensRegex.Replace(tail, " ");
        }

        tail = tail.Replace("()", string.Empty, StringComparison.Ordinal);
        tail = NormalizeSpaces(tail).Trim('-', ' ', ',', '.');
        return string.IsNullOrWhiteSpace(tail) ? "Main Branch" : tail;
    }

    private static int FindBranchSeparatorIndex(string text)
    {
        var spacedDash = text.IndexOf(" -", StringComparison.Ordinal);
        if (spacedDash >= 4)
            return spacedDash;

        var dashSpace = text.IndexOf("- ", StringComparison.Ordinal);
        if (dashSpace >= 4)
            return dashSpace;

        for (int i = 4; i < text.Length - 1; i++)
        {
            if (text[i] == '-' && char.IsLetter(text[i - 1]) && char.IsLetter(text[i + 1]))
                return i;
        }

        return -1;
    }

    private static string StripTrailingCorporateWords(string value)
    {
        var cleaned = Regex.Replace(
            value,
            @"\b(private\s+limited|pvt\.?\s*ltd\.?|limited|ltd\.?)\b\.?$",
            string.Empty,
            RegexOptions.IgnoreCase);
        return NormalizeSpaces(cleaned).Trim('-', ' ', ',');
    }

    private static string NormalizeSpaces(string input) =>
        string.IsNullOrWhiteSpace(input) ? string.Empty : MultiSpaceRegex.Replace(input.Trim(), " ");
}
