using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.Models;

public enum DocumentRequirementMode
{
    GrnOnlyRequired = 0,
    PoAndGrnRequired = 1,
    NotRequired = 2
}

public enum PartyRuleScope
{
    AllLocations = 0,
    Location = 1,
    Sale = 2
}

public sealed class PartyGroupRule
{
    public string GroupKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public DocumentRequirementMode Mode { get; set; } = DocumentRequirementMode.GrnOnlyRequired;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class PartyLocationRule
{
    public string LocationKey { get; set; } = string.Empty;
    public string GroupKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? PartyId { get; set; }
    public DocumentRequirementMode Mode { get; set; } = DocumentRequirementMode.NotRequired;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class SaleDocumentRule
{
    public string SaleKey { get; set; } = string.Empty;
    public string BillRefNo { get; set; } = string.Empty;
    public string PartyName { get; set; } = string.Empty;
    public DocumentRequirementMode Mode { get; set; } = DocumentRequirementMode.NotRequired;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class PartyRuleBook
{
    /// <summary>
    /// Optional fallback for parties without a specific group/location/sale rule.
    /// Null = follow Excel row's GRN Required column; non-null forces all unconfigured parties to this rule.
    /// </summary>
    public DocumentRequirementMode? DefaultOtherPartiesMode { get; set; } = DocumentRequirementMode.GrnOnlyRequired;

    public List<PartyGroupRule> GroupRules { get; set; } = new();
    public List<PartyLocationRule> LocationRules { get; set; } = new();
    public List<SaleDocumentRule> SaleRules { get; set; } = new();
    public DateTime UpdatedAtUtc { get; set; } = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public string? UpdatedBy { get; set; }

    public static PartyRuleBook CreateDefault()
    {
        var baseline = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return new PartyRuleBook
        {
            DefaultOtherPartiesMode = null, // Default: selected chains + Excel GRN=Yes rows require GRN (Admin can switch to All Parties = GRN Only)
            UpdatedAtUtc = baseline,
            GroupRules = new List<PartyGroupRule>
            {
                new()
                {
                    GroupKey = "RATNADEEP",
                    DisplayName = "Ratnadeep",
                    Mode = DocumentRequirementMode.PoAndGrnRequired,
                    UpdatedAtUtc = baseline
                },
                new()
                {
                    GroupKey = "VIJETHA",
                    DisplayName = "Vijetha",
                    Mode = DocumentRequirementMode.GrnOnlyRequired,
                    UpdatedAtUtc = baseline
                },
                new()
                {
                    GroupKey = "MORE RETAIL",
                    DisplayName = "More Retail",
                    Mode = DocumentRequirementMode.GrnOnlyRequired,
                    UpdatedAtUtc = baseline
                },
                new()
                {
                    GroupKey = "KPN FARM FRESH",
                    DisplayName = "KPN Farm Fresh",
                    Mode = DocumentRequirementMode.GrnOnlyRequired,
                    UpdatedAtUtc = baseline
                },
                new()
                {
                    GroupKey = "AVENUE SUPERMARTS (DMART)",
                    DisplayName = "Avenue Supermarts (DMart)",
                    Mode = DocumentRequirementMode.GrnOnlyRequired,
                    UpdatedAtUtc = baseline
                }
            }
        };
    }

    public static string BuildSaleKey(string billRefNo, DateTime billDate) =>
        $"{(billRefNo ?? string.Empty).Trim().ToUpperInvariant()}|{billDate:yyyyMMdd}";
}

public sealed record ResolvedDocumentRequirement(
    DocumentRequirementMode Mode,
    PartyRuleScope AppliedScope,
    PartyNameParts PartyParts,
    bool IsExplicitRule);

public static class PartyDocumentRuleExtensions
{
    public static string ToDisplayLabel(this DocumentRequirementMode mode) => mode switch
    {
        DocumentRequirementMode.PoAndGrnRequired => "PO & GRN Required",
        DocumentRequirementMode.GrnOnlyRequired => "Only GRN Required",
        DocumentRequirementMode.NotRequired => "No PO / GRN Needed",
        _ => "Unknown"
    };

    public static bool RequiresPo(this DocumentRequirementMode mode) =>
        mode == DocumentRequirementMode.PoAndGrnRequired;

    public static bool RequiresGrn(this DocumentRequirementMode mode) =>
        mode is DocumentRequirementMode.PoAndGrnRequired or DocumentRequirementMode.GrnOnlyRequired;

    /// <summary>
    /// Sort priority for Party Chain list: PO + GRN first (0), GRN Only second (1), Not Needed / others last (2).
    /// </summary>
    public static int GetSortRank(this DocumentRequirementMode mode) => mode switch
    {
        DocumentRequirementMode.PoAndGrnRequired => 0,
        DocumentRequirementMode.GrnOnlyRequired => 1,
        _ => 2
    };

    public static ResolvedDocumentRequirement ResolveRequirement(this PartyRuleBook? rules, Sale sale)
    {
        var effective = rules ?? PartyRuleBook.CreateDefault();
        var parts = PartyNameParser.Parse(sale.PartyName);
        var saleKey = PartyRuleBook.BuildSaleKey(sale.BillRefNo, sale.BillDate);

        // 1. Selected Sale override (highest priority)
        var saleRule = effective.SaleRules.FirstOrDefault(r =>
            r.SaleKey.Equals(saleKey, StringComparison.OrdinalIgnoreCase) ||
            (string.IsNullOrWhiteSpace(r.SaleKey) && r.BillRefNo.Equals(sale.BillRefNo.Trim(), StringComparison.OrdinalIgnoreCase)));
        if (saleRule != null)
            return new ResolvedDocumentRequirement(saleRule.Mode, PartyRuleScope.Sale, parts, IsExplicitRule: true);

        // 2. Specific Location / Branch override
        var locRule = effective.LocationRules.FirstOrDefault(r =>
            (!string.IsNullOrWhiteSpace(sale.PartyId) && !string.IsNullOrWhiteSpace(r.PartyId) &&
             r.PartyId.Equals(sale.PartyId.Trim(), StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(parts.LocationKey) &&
             r.LocationKey.Equals(parts.LocationKey, StringComparison.OrdinalIgnoreCase)));
        if (locRule != null)
            return new ResolvedDocumentRequirement(locRule.Mode, PartyRuleScope.Location, parts, IsExplicitRule: true);

        // 3. Chain / All Locations party group rule ("despite their location")
        var groupRule = effective.GroupRules.FirstOrDefault(r =>
            !string.IsNullOrWhiteSpace(parts.GroupKey) &&
            r.GroupKey.Equals(parts.GroupKey, StringComparison.OrdinalIgnoreCase));
        if (groupRule != null)
            return new ResolvedDocumentRequirement(groupRule.Mode, PartyRuleScope.AllLocations, parts, IsExplicitRule: true);

        // 4. Fallback: Admin's DefaultOtherPartiesMode or Excel sheet's GRN REQUIRED column
        if (effective.DefaultOtherPartiesMode.HasValue)
            return new ResolvedDocumentRequirement(effective.DefaultOtherPartiesMode.Value, PartyRuleScope.AllLocations, parts, IsExplicitRule: false);

        var excelMode = sale.GrnRequired == GrnRequired.Yes
            ? DocumentRequirementMode.GrnOnlyRequired
            : DocumentRequirementMode.NotRequired;

        return new ResolvedDocumentRequirement(excelMode, PartyRuleScope.AllLocations, parts, IsExplicitRule: false);
    }
}
