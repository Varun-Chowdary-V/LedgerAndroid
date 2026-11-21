namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;

public sealed class AliasService : IAliasService
{
    private readonly Dictionary<string, string> _aliasMap; // normalized raw -> canonical
    private readonly Dictionary<string, Salesperson> _salespeople; // canonical -> Salesperson

    public AliasService(IEnumerable<Salesperson> salespeople)
    {
        _salespeople = new Dictionary<string, Salesperson>(StringComparer.OrdinalIgnoreCase);
        _aliasMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sp in salespeople)
        {
            _salespeople[sp.CanonicalName] = sp;
            _aliasMap[sp.CanonicalName.Normalize()] = sp.CanonicalName;

            foreach (var alias in sp.Aliases)
            {
                _aliasMap[alias.Normalize()] = sp.CanonicalName;
            }
        }
    }

    public string ResolveCanonicalName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return string.Empty;

        var normalized = rawName.Normalize();
        return _aliasMap.TryGetValue(normalized, out var canonical) ? canonical : string.Empty;
    }

    public IReadOnlyList<Salesperson> GetAllSalespeople()
    {
        return _salespeople.Values
            .Where(sp => !sp.IsAdminOnly)
            .OrderBy(sp => sp.CanonicalName)
            .ToList();
    }

    public Salesperson? GetSalesperson(string canonicalName)
    {
        return _salespeople.TryGetValue(canonicalName, out var sp) ? sp : null;
    }

    public bool IsAdminOnly(string canonicalName)
    {
        return _salespeople.TryGetValue(canonicalName, out var sp) && sp.IsAdminOnly;
    }
}