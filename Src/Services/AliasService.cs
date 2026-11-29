namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;

public sealed class AliasService : IAliasService
{
    private readonly object _lock = new();
    private readonly Dictionary<string, Salesperson> _byId; // SalespersonId -> Salesperson

    public AliasService(IEnumerable<Salesperson> salespeople)
    {
        _byId = new Dictionary<string, Salesperson>(StringComparer.OrdinalIgnoreCase);

        foreach (var sp in salespeople)
        {
            AddSalesperson(sp);
        }
    }

    public Salesperson? GetSalespersonById(string salespersonId)
    {
        var normalized = IdGenerator.NormalizeSalespersonId(salespersonId);
        if (string.IsNullOrEmpty(normalized))
            return null;

        lock (_lock)
            return _byId.TryGetValue(normalized, out var sp) ? sp : null;
    }

    public IReadOnlyList<Salesperson> GetAllSalespeople()
    {
        lock (_lock)
        {
            return _byId.Values
                .Where(sp => !sp.IsAdminOnly && IdGenerator.IsValidSalespersonId(sp.Id))
                .OrderBy(sp => sp.DisplayName)
                .ToList();
        }
    }

    public bool IsAdminOnly(string salespersonId)
    {
        var normalized = IdGenerator.NormalizeSalespersonId(salespersonId);
        if (string.IsNullOrEmpty(normalized))
            return false;

        lock (_lock)
            return _byId.TryGetValue(normalized, out var sp) && sp.IsAdminOnly;
    }

    public void AddSalesperson(Salesperson sp)
    {
        if (sp == null)
            return;

        var key = IdGenerator.NormalizeSalespersonId(sp.Id);
        if (string.IsNullOrEmpty(key))
            return;

        sp.Id = key;
        lock (_lock)
            _byId[key] = sp;
    }
}
