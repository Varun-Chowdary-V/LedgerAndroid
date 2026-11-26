using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;

namespace LedgerAndroid.Src.Utility;

/// <summary>
/// Admin-only interactive 3-scope rule configurator:
/// prompts whether a PO/GRN requirement change (such as "No PO / GRN Needed")
/// applies to the Selected Sale, This Location, or All Locations of that party chain.
/// </summary>
public static class AdminRulePromptHelper
{
    public static async Task<OperationResult?> PromptAndApplyRuleAsync(
        ISalesService salesService,
        SaleDocumentTrackingItem item,
        string? actingUsername)
    {
        if (Shell.Current == null || item == null)
            return null;

        var saleChoice = $"Selected Sale only (Bill #{item.SaleItem.BillRefNo})";
        var locationChoice = $"This Location only ({item.LocationDisplay})";
        var allLocationsChoice = $"All Locations ({item.PartyGroupDisplayName} everywhere)";

        var scopePicked = await Shell.Current.DisplayActionSheetAsync(
            $"Configure PO / GRN Rule · {item.PartyGroupDisplayName}",
            "Cancel",
            null,
            saleChoice,
            locationChoice,
            allLocationsChoice);

        if (string.IsNullOrWhiteSpace(scopePicked) || scopePicked == "Cancel")
            return null;

        const string notNeededChoice = "No PO / GRN Needed";
        const string grnOnlyChoice = "Only GRN Required";
        const string poAndGrnChoice = "PO & GRN Required";

        var modePicked = await Shell.Current.DisplayActionSheetAsync(
            $"Select requirement for: {scopePicked}",
            "Cancel",
            null,
            notNeededChoice,
            grnOnlyChoice,
            poAndGrnChoice);

        if (string.IsNullOrWhiteSpace(modePicked) || modePicked == "Cancel")
            return null;

        var mode = modePicked switch
        {
            poAndGrnChoice => DocumentRequirementMode.PoAndGrnRequired,
            grnOnlyChoice => DocumentRequirementMode.GrnOnlyRequired,
            _ => DocumentRequirementMode.NotRequired
        };

        if (scopePicked == saleChoice)
        {
            return await salesService.UpdateSaleRuleAsync(
                item.SaleItem.BillRefNo,
                item.SaleItem.BillDate,
                item.SaleItem.PartyName,
                mode,
                actingUsername);
        }

        if (scopePicked == locationChoice)
        {
            var locDisplay = $"{item.PartyGroupDisplayName} - {item.LocationDisplay}";
            return await salesService.UpdatePartyLocationRuleAsync(
                item.LocationKey,
                item.PartyGroupKey,
                locDisplay,
                item.SaleItem.PartyId,
                mode,
                actingUsername);
        }

        return await salesService.UpdatePartyGroupRuleAsync(
            item.PartyGroupKey,
            item.PartyGroupDisplayName,
            mode,
            actingUsername);
    }
}
