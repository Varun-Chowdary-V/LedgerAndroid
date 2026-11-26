using System.Text.Json.Serialization;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.Models;

public sealed class User
{
    public string Username { get; set; } = string.Empty;
    public Role Role { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public string Salt { get; set; } = string.Empty;
    public string? LinkedSalespersonId { get; set; } // SalespersonId (e.g. "SMN00001") for Salesperson role
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string SecurityQuestion { get; set; } = string.Empty;
    public string SecurityAnswerHash { get; set; } = string.Empty;
    public string SecurityAnswerSalt { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [JsonIgnore]
    public string DisplayName => !string.IsNullOrWhiteSpace(FullName) ? FullName : Username;

    [JsonIgnore]
    public string StatusDisplay => IsActive ? "Active" : "Inactive";

    [JsonIgnore]
    public string RoleDisplay => Role.ToDisplayString();

    [JsonIgnore]
    public string Initials
    {
        get
        {
            var source = !string.IsNullOrWhiteSpace(FullName) ? FullName : Username;
            if (string.IsNullOrWhiteSpace(source))
                return "U";

            var parts = source.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
                return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";

            return source.Length >= 2
                ? source[..2].ToUpperInvariant()
                : source[..1].ToUpperInvariant();
        }
    }
}