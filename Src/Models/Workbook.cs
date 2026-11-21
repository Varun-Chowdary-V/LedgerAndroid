namespace LedgerAndroid.Src.Models;

public sealed class Workbook
{
    public IReadOnlyList<Sale> Sales { get; init; } = Array.Empty<Sale>();
    public IReadOnlyList<SaleHistory> SalesHistory { get; init; } = Array.Empty<SaleHistory>();
    public IReadOnlyList<Return> Returns { get; init; } = Array.Empty<Return>();
    public IReadOnlyList<Amendment> Amendments { get; init; } = Array.Empty<Amendment>();
    public DateTime LoadedAt { get; init; }
    public bool IsValid { get; init; }
    public string? ValidationError { get; init; }
}

public sealed class MailboxConfig
{
    public string ImapHost { get; init; } = "outlook.office365.com";
    public int ImapPort { get; init; } = 993;
    public bool ImapUseSsl { get; init; } = true;
    public string ImapUsername { get; init; } = string.Empty; // Set at build
    public string ImapPassword { get; init; } = string.Empty; // Set at build
    public string SearchKeyword { get; init; } = "sales register";
}