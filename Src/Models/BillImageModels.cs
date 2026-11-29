namespace LedgerAndroid.Src.Models;

public static class BillImageCategory
{
    public const string PoGrn = "PO / GRN";
    public const string Sale = "Sale Bill";
    public const string Receipt = "Receipt / Payment";
    public const string Return = "Return";
    public const string Amendment = "Amendment";
}

public static class BillRecordKind
{
    public const string Sale = "Sale";
    public const string Return = "Return";
    public const string Amendment = "Amendment";
}

/// <summary>
/// Metadata entry describing a compressed bill/GRN/PO/receipt image stored locally and on Google Drive Hub.
/// Raw image bytes are never kept in memory or index JSON; only GZip-compressed payloads live on disk/Drive.
/// </summary>
public sealed class BillImageAttachment
{
    public string Id { get; set; } = string.Empty;
    public string BillKey { get; set; } = string.Empty;
    public string BillRefNo { get; set; } = string.Empty;
    public DateTime BillDate { get; set; }
    public string RecordKind { get; set; } = BillRecordKind.Sale;
    public string Category { get; set; } = BillImageCategory.Sale;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "image/jpeg";
    public long OriginalBytes { get; set; }
    public long CompressedBytes { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string UploadedBy { get; set; } = string.Empty;
    public string UploadedByRole { get; set; } = string.Empty;
    public string PartyId { get; set; } = string.Empty;
    public string PartyName { get; set; } = string.Empty;
    public string SalespersonId { get; set; } = string.Empty;
    public string? DriveFileId { get; set; }
    public bool IsPendingUpload { get; set; }

    public static string BuildBillKey(string? billRefNo, DateTime billDate)
    {
        var cleanRef = (billRefNo ?? string.Empty).Trim().ToUpperInvariant();
        return billDate.Year >= 1900
            ? $"{cleanRef}|{billDate:yyyyMMdd}"
            : cleanRef;
    }
}

/// <summary>
/// In-form staged image already compressed into GZip format before saving.
/// </summary>
public sealed class StagedBillImage
{
    public string LocalId { get; init; } = Guid.NewGuid().ToString("N");
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = "image/jpeg";
    public string Category { get; init; } = BillImageCategory.Sale;
    public long OriginalBytes { get; init; }
    public long CompressedBytes { get; init; }
    public required byte[] CompressedPayload { get; init; }

    public int SavedPercent => OriginalBytes > 0 && CompressedBytes < OriginalBytes
        ? (int)Math.Round((1.0 - (double)CompressedBytes / OriginalBytes) * 100.0)
        : 0;

    public string SizeSummary => SavedPercent > 0
        ? $"{FormatBytes(CompressedBytes)} compressed (was {FormatBytes(OriginalBytes)}, -{SavedPercent}%)"
        : $"{FormatBytes(CompressedBytes)} compressed";

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        if (bytes < 1024 * 1024)
            return $"{bytes / 1024.0:F0} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }
}

public sealed class BillImageOpenResult
{
    public bool Success { get; init; }
    public byte[]? ImageBytes { get; init; }
    public string ContentType { get; init; } = "image/jpeg";
    public string? ErrorMessage { get; init; }
}
