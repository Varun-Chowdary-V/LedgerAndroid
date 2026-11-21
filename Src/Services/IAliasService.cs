namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;

public interface IAliasService
{
    string ResolveCanonicalName(string rawName);
    IReadOnlyList<Salesperson> GetAllSalespeople();
    Salesperson? GetSalesperson(string canonicalName);
    bool IsAdminOnly(string canonicalName);
}