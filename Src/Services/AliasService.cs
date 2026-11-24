namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;

public sealed class AliasService : IAliasService
{
    private readonly Dictionary<string, Salesperson> _byId; // SalespersonId -> Salesperson

    public AliasService(IEnumerable<Salesperson> salespeople)
    {
        _byId = new Dictionary<string, Salesperson>(StringComparer.OrdinalIgnoreCase);

        foreach (var sp in salespeople)
        {
            if (!string.IsNullOrWhiteSpace(sp.Id))
            {
                _byId[sp.Id.Trim()] = sp;
            }
        }
    }

    public Salesperson? GetSalespersonById(string salespersonId)
    {
        if (string.IsNullOrWhiteSpace(salespersonId))
            return null;

        return _byId.TryGetValue(salespersonId.Trim(), out var sp) ? sp : null;
    }

    public IReadOnlyList<Salesperson> GetAllSalespeople()
    {
        return _byId.Values
            .Where(sp => !sp.IsAdminOnly)
            .OrderBy(sp => sp.DisplayName)
            .ToList();
    }

    public bool IsAdminOnly(string salespersonId)
    {
        return _byId.TryGetValue(salespersonId, out var sp) && sp.IsAdminOnly;
    }

    public void AddSalesperson(Salesperson sp)
    {
        if (sp == null || string.IsNullOrWhiteSpace(sp.Id))
            return;

        var key = sp.Id.Trim();
        _byId[key] = sp;
    }
}
