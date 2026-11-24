namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;

public interface IAliasService
{
    /// <summary>Looks up a salesperson by their ID code (e.g. "SMN00001").</summary>
    Salesperson? GetSalespersonById(string salespersonId);

    /// <summary>Returns all non-admin salespeople, ordered by display name.</summary>
    IReadOnlyList<Salesperson> GetAllSalespeople();

    /// <summary>True if the given salesperson ID is admin-only (GSTIN, Vacant, etc.).</summary>
    bool IsAdminOnly(string salespersonId);

    /// <summary>Registers or updates a salesperson.</summary>
    void AddSalesperson(Salesperson salesperson);
}
