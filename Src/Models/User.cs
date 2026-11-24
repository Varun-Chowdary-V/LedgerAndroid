namespace LedgerAndroid.Src.Models;

public sealed class User
{
    public string Username { get; init; } = string.Empty;
    public Role Role { get; init; }
    public string PasswordHash { get; init; } = string.Empty;
    public string Salt { get; init; } = string.Empty;
    public string? LinkedSalespersonId { get; init; } // SalespersonId (e.g. "SMN00001") for Salesperson role
}
