namespace LedgerAndroid.Src.Models;

/// <summary>
/// Build-time configuration. These values are injected at build time and NOT checked into source control.
/// Use a secure build pipeline (GitHub Actions secrets, Azure DevOps variables, etc.) to inject these values.
/// </summary>
public static class BuildConfig
{
    // IMAP Configuration (injected at build)
    public static string ImapUsername => ""; // Dedicated Outlook mailbox email
    public static string ImapPassword => ""; // App password for the mailbox

    // User accounts (injected at build) - password hashes are bcrypt/Argon2 with salt
    // Format: username, role, linkedSalesperson, passwordHash, salt
    public static readonly User[] Users = Array.Empty<User>();

    // Alias mappings (injected at build) - canonical name -> list of raw variants
    // These map the 30 raw workbook spellings to ~21 canonical salespeople
    public static readonly Salesperson[] Salespeople = Array.Empty<Salesperson>();

    // Validate that build config has been properly injected
    public static bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ImapUsername) &&
        !string.IsNullOrWhiteSpace(ImapPassword) &&
        Users.Length > 0 &&
        Salespeople.Length > 0;
}