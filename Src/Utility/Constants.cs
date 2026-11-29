namespace LedgerAndroid.Src.Utility;

public static class Constants
{
    // IMAP Configuration
    public const string ImapHost = "outlook.office365.com";
    public const int ImapPort = 993;
    public const bool ImapUseSsl = true;
    public const string SearchKeyword = "sales register";

    // Canonical Workbook Sheet Names (parser accepts Sale%, Return%, Amindment%/Amendment% and merges multiple matches)
    public const string SalesSheetName = "Sales";
    public const string SalesHistorySheetName = "Sales";
    public const string ReturnSheetName = "Return";
    public const string AmendmentSheetName = "Amendment";

    public static bool IsSalesSheetName(string? sheetName)
    {
        var trimmed = sheetName?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return false;

        // Match Sale* (e.g., Sales, Sale, Sale1, Sales 2024 to) while excluding Salesperson/Salesman stock or summary tabs.
        return trimmed.StartsWith("Sale", StringComparison.OrdinalIgnoreCase) &&
               !trimmed.StartsWith("Salesperson", StringComparison.OrdinalIgnoreCase) &&
               !trimmed.StartsWith("Salesman", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsReturnSheetName(string? sheetName)
    {
        var trimmed = sheetName?.Trim();
        return !string.IsNullOrEmpty(trimmed) &&
               trimmed.StartsWith("Return", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsAmendmentSheetName(string? sheetName)
    {
        var trimmed = sheetName?.Trim();
        return !string.IsNullOrEmpty(trimmed) &&
               (trimmed.StartsWith("Amindment", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Amendment", StringComparison.OrdinalIgnoreCase));
    }

    // Column counts
    public const int SalesColumnCount = 19; // A-S
    public const int SalesHistoryColumnCount = 19; // A-S
    public const int ReturnColumnCount = 8; // A-H
    public const int AmendmentColumnCount = 5; // B-F

    // Cache
    public const string CacheFileName = "workbook_cache_v5.json";
    public const string LastUpdatedFileName = "last_updated_v5.txt";
    public const string UploadedWorkbookFileName = "uploaded_sales_register.xlsx";
    public const string UploadedWorkbookNamePrefKey = "uploaded_excel_name";

    // Central Google Drive Hub sync & offline queue
    public const string CloudBaseWorkbookCacheFileName = "cloud_base_workbook_v5.json";
    public const string PendingDeltasFileName = "pending_deltas_v1.json";
    public const string CustomPartiesFileName = "custom_parties_v1.json";
    public const string CustomSalespeopleFileName = "custom_salespeople_v1.json";
    public const string PartyRulesFileName = "party_rules_v1.json";
    public const string PartyRulesPendingSyncPrefKey = "party_rules_pending_cloud_sync";
    public const string RetentionPolicyFileName = "retention_policy_v1.json";
    public const string RetentionPolicyPendingSyncPrefKey = "retention_policy_pending_cloud_sync";
    public const string RetentionArchiveFileName = "retention_archive_v1.json.gz";
    public const string RetentionArchiveSummaryFileName = "retention_archive_summary_v1.json";
    public const string BillImagesIndexFileName = "bill_images_index_v1.json";
    public const string BillImagesCacheDirName = "bill_images_cache";
    public const string CloudWorkbookVersionPrefKey = "cloud_workbook_version";
    public const string CloudWorkbookUpdatedUtcPrefKey = "cloud_workbook_updated_utc";
    public const string UsersPendingSyncPrefKey = "users_pending_cloud_sync";

    // Session
    public const string SessionKey = "ledger_session";

    // Performance
    public const int DefaultPageSize = 50;
    public const int MaxLoadTimeMs = 5000; // 5 seconds target
}

public static class SheetColumns
{
    // Sales / Sales History columns (A-S, 19 columns with Salesperson ID column at C)
    public const int Month = 0;              // A
    public const int SalespersonName = 1;    // B
    public const int SalespersonId = 2;      // C
    public const int BillDate = 3;           // D
    public const int BillRefNo = 4;          // E
    public const int PartyName = 5;          // F
    public const int NetSales = 6;           // G
    public const int CrAdj = 7;             // H
    public const int DeliveryStatus = 8;     // I
    public const int GrnRequired = 9;        // J
    public const int GrnNumber = 10;         // K
    public const int GrnDate = 11;           // L
    public const int GrnAmount = 12;         // M
    public const int PoNumber = 13;          // N
    public const int PaymentDate = 14;       // O
    public const int PaymentAmount = 15;     // P
    public const int Damage = 16;            // Q
    public const int Remarks = 17;           // R
    // Column S ("check") is ignored

    // Return columns (A-H, 8 columns)
    public const int ReturnMonth = 0;              // A
    public const int ReturnSalespersonName = 1;    // B
    public const int ReturnSalespersonId = 2;      // C
    public const int ReturnBillDate = 3;           // D
    public const int ReturnBillRefNo = 4;          // E
    public const int ReturnPartyName = 5;          // F
    public const int ReturnNetSales = 6;           // G
    public const int ReturnReason = 7;             // H

    // Amendment columns (B-F, 5 columns) - Note: starts at B (index 1)
    public const int AmendmentBillDate = 1;
    public const int AmendmentBillRefNo = 2;
    public const int AmendmentPartyName = 3;
    public const int AmendmentNetSales = 4;
    public const int AmendmentText = 5;
}
