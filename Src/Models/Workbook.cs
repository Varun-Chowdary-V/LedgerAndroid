namespace LedgerAndroid.Src.Models;

public sealed class Workbook
{
    public List<Sale> Sales { get; set; } = default
        ;
    public List<Sale> SalesHistory { get; set; } = default
        ;
    public List<Return> Returns { get; set; } = default
        ;
    public List<Amendment> Amendments { get; set; } = default
        ;
    public DateTime LoadedAt { get; set; }
    public bool IsValid { get; set; }
    public string? ValidationError { get; set; }
}

public sealed class MailboxConfig
{
    public string ImapHost { get; set; } = "outlook.office365.com";
    public int ImapPort { get; set; } = 993;
    public bool ImapUseSsl { get; set; } = true;
    public string ImapUsername { get; set; } = string.Empty; // Set at build
    public string ImapPassword { get; set; } = string.Empty; // Set at build
    public string SearchKeyword { get; set; } = "sales register";
}