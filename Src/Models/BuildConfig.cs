namespace LedgerAndroid.Src.Models;

/// <summary>
/// Build-time configuration. These values are injected at build time and NOT checked into source control.
/// </summary>
public static class BuildConfig
{
    // IMAP Configuration (injected at build)
    public static string ImapUsername => ""; // Dedicated Outlook mailbox email
    public static string ImapPassword => ""; // App password for the mailbox

    // User accounts (injected at build) - password hashes are bcrypt/Argon2 with salt
    // Format: username, role, linkedSalespersonId, passwordHash, salt
    public static readonly User[] Users = new User[]
    {
        new()
        {
            Username = "demo",
            Role = Role.Admin,
            LinkedSalespersonId = "SMN00000",
            PasswordHash = "AQAAAAEAACcSAAAAEITdyQ2kROK4k+HA0MC2sI8p8W3xJdMZ2Y8n5kJ7gKb5T8G0fIqb5T8G0fIqb5T8G0fIq",
            Salt = "dGhlc2VjdXJl"
        },
        new()
        {
            Username = "salesperson",
            Role = Role.Salesperson,
            LinkedSalespersonId = "SMN00001",
            PasswordHash = "AQAAAAEAACcSAAAAEITdyQ2kROK4k+HA0MC2sI8p8W3xJdMZ2Y8n5kJ7gKb5T8G0fIqb5T8G0fIqb5T8G0fIq",
            Salt = "dGhlc2VjdXJl"
        }
    };

    // Salesperson definitions mapped to ID codes from the workbook
    public static readonly Salesperson[] Salespeople = new Salesperson[]
    {
        new()
        {
            Id = "SMN00000",
            DisplayName = "Demo Sales",
            Aliases = new[] { "demo", "demo sales", "Demo Sales" },
            IsAdminOnly = false
        },
        new()
        {
            Id = "SMN00001",
            DisplayName = "Chodi Sandeep Kumar Dora",
            Aliases = new[] { "Chodi Sandeep Kumar Dora  - SMN00001", "Chodi Sandeep Kumar Dora" },
            IsAdminOnly = false
        },
        new()
        {
            Id = "SMN00002",
            DisplayName = "Palakollu Kranthi Kumar",
            Aliases = new[] { "PALAKOLLU KRANTHI KUMAR  - SMN00002", "PALAKOLLU KRANTHI KUMAR", "Palakollu Kranthi Kumar", "KAPARTI PAVAN  - SMN00002" },
            IsAdminOnly = false
        },
        new()
        {
            Id = "SMN00003",
            DisplayName = "Mudhiraj Naga Raju",
            Aliases = new[] { "Mudhiraj Naga Raju  - SMN00003", "Mudhiraj Naga Raju", "Sandeep Kumar Ch - SMN00003" },
            IsAdminOnly = false
        },
        new()
        {
            Id = "SMN00004",
            DisplayName = "Chukkala Dharababu",
            Aliases = new[] { "CHUKKALA DHARABABU - SMN00004", "NAVEEN POILULA  - SMN00004", "KAPARTI PAVAN  - SMN00004", "KAPARTI PAVAN", "PISIKA HARISH", "REPANLA CHINNA", "Vacant" },
            IsAdminOnly = false
        },
        new()
        {
            Id = "SMN00005",
            DisplayName = "Palakollu Kranthi Kumar",
            Aliases = new[] { "Palakollu Kranthi Kumar   - SMN00005" },
            IsAdminOnly = false
        },
        new()
        {
            Id = "SMN00006",
            DisplayName = "Kyasagoni Lokesh Goud",
            Aliases = new[] { "Kyasagoni Lokesh Goud - SMN00006", "Kyasagoni Lokesh Goud" },
            IsAdminOnly = false
        },
        new()
        {
            Id = "SMN00007",
            DisplayName = "Gadipe Shiva Prasad",
            Aliases = new[] { "Gadipe Shiva Prasad - SMN00007", "Gadipe Shiva Prasad" },
            IsAdminOnly = false
        },
        new()
        {
            Id = "SMMSSAPP",
            DisplayName = "SS Salesman",
            Aliases = new[] { "SS Salesman" },
            IsAdminOnly = false
        }
    };

    // Validate that build config has been properly injected
    public static bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ImapUsername) &&
        !string.IsNullOrWhiteSpace(ImapPassword) &&
        Users.Length > 0 &&
        Salespeople.Length > 0;
}
