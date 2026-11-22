namespace LedgerAndroid.Src.Utility;

public static class Constants
{
    // IMAP Configuration
    public const string ImapHost = "outlook.office365.com";
    public const int ImapPort = 993;
    public const bool ImapUseSsl = true;
    public const string SearchKeyword = "sales register";

    // Workbook Sheet Names (exact from source)
    public const string SalesSheetName = "Sales";
    public const string SalesHistorySheetName = "Sales 2024 to";
    public const string ReturnSheetName = "RETURN";
    public const string AmendmentSheetName = "Amindment";

    // Column counts
    public const int SalesColumnCount = 17; // A-Q
    public const int SalesHistoryColumnCount = 17; // A-Q
    public const int ReturnColumnCount = 7; // A-G
    public const int AmendmentColumnCount = 5; // B-F

    // Cache
    public const string CacheFileName = "workbook_cache.json";
    public const string LastUpdatedFileName = "last_updated.txt";

    // Session
    public const string SessionKey = "ledger_session";

    // Performance
    public const int DefaultPageSize = 50;
    public const int MaxLoadTimeMs = 5000; // 5 seconds target

    public static int Month { get; internal set; }
    public static int SalespersonName { get; internal set; }
    public static int BillDate { get; internal set; }
    public static int BillRefNo { get; internal set; }
    public static int PartyName { get; internal set; }
    public static int Remarks { get; internal set; }
    public static int Damage { get; internal set; }
    public static int PaymentAmount { get; internal set; }
    public static int PaymentDate { get; internal set; }
    public static int PoNumber { get; internal set; }
    public static int GrnAmount { get; internal set; }
    public static int GrnDate { get; internal set; }
    public static int NetSales { get; internal set; }
    public static int CrAdj { get; internal set; }
    public static int DeliveryStatus { get; internal set; }
    public static int GrnRequired { get; internal set; }
    public static int GrnNumber { get; internal set; }
    public static int ReturnMonth { get; internal set; }
    public static int ReturnSalespersonName { get; internal set; }
    public static int ReturnBillDate { get; internal set; }
    public static int ReturnBillRefNo { get; internal set; }
    public static int ReturnPartyName { get; internal set; }
    public static int ReturnNetSales { get; internal set; }
    public static int ReturnReason { get; internal set; }
    public static int AmendmentBillDate { get; internal set; }
    public static int AmendmentBillRefNo { get; internal set; }
    public static int AmendmentPartyName { get; internal set; }
    public static int AmendmentNetSales { get; internal set; }
    public static int AmendmentText { get; internal set; }
}

public static class SheetColumns
{
    // Sales / Sales History columns (A-Q, 17 columns)
    public const int Month = 0;
    public const int SalespersonName = 1;
    public const int BillDate = 2;
    public const int BillRefNo = 3;
    public const int PartyName = 4;
    public const int NetSales = 5;
    public const int CrAdj = 6;
    public const int DeliveryStatus = 7;
    public const int GrnRequired = 8;
    public const int GrnNumber = 9;
    public const int GrnDate = 10;
    public const int GrnAmount = 11;
    public const int PoNumber = 12;
    public const int PaymentDate = 13;
    public const int PaymentAmount = 14;
    public const int Damage = 15;
    public const int Remarks = 16;

    // Return columns (A-G, 7 columns)
    public const int ReturnMonth = 0;
    public const int ReturnSalespersonName = 1;
    public const int ReturnBillDate = 2;
    public const int ReturnBillRefNo = 3;
    public const int ReturnPartyName = 4;
    public const int ReturnNetSales = 5;
    public const int ReturnReason = 6;

    // Amendment columns (B-F, 5 columns) - Note: starts at B (index 1)
    public const int AmendmentBillDate = 1;
    public const int AmendmentBillRefNo = 2;
    public const int AmendmentPartyName = 3;
    public const int AmendmentNetSales = 4;
    public const int AmendmentText = 5;
}