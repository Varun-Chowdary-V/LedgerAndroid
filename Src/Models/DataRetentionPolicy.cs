namespace LedgerAndroid.Src.Models;

public enum DataRetentionAction
{
    Compress = 0,
    Delete = 1
}

public sealed class DataRetentionPolicy
{
    public const int MinimumRetentionMonths = 1;
    public const int MaximumRetentionMonths = 120;
    public const int DefaultRetentionMonths = 36;

    public int RetentionMonths { get; set; } = DefaultRetentionMonths;
    public DataRetentionAction Action { get; set; } = DataRetentionAction.Compress;
    public bool RemoveDuplicatesOnMerge { get; set; } = true;
    public DateTime UpdatedAtUtc { get; set; } = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public string? UpdatedBy { get; set; }

    public int GetEffectiveMonths() =>
        Math.Clamp(RetentionMonths, MinimumRetentionMonths, MaximumRetentionMonths);

    public DateTime GetCutoffDate() =>
        DateTime.Today.AddMonths(-GetEffectiveMonths());

    public static DataRetentionPolicy CreateDefault() => new()
    {
        RetentionMonths = DefaultRetentionMonths,
        Action = DataRetentionAction.Compress,
        RemoveDuplicatesOnMerge = true,
        UpdatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
    };
}

public sealed class RetentionArchiveSummary
{
    public int ArchivedSalesCount { get; set; }
    public int ArchivedReturnsCount { get; set; }
    public int ArchivedAmendmentsCount { get; set; }
    public DateTime? OldestBillDate { get; set; }
    public DateTime? NewestBillDate { get; set; }
    public long CompressedBytes { get; set; }
    public long UncompressedBytes { get; set; }
    public DateTime? LastRunAtUtc { get; set; }
    public string? ArchiveFilePath { get; set; }

    public int TotalArchivedRecords =>
        ArchivedSalesCount + ArchivedReturnsCount + ArchivedAmendmentsCount;
}

public sealed class RetentionExecutionResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
    public string? ErrorMessage { get; init; }
    public int DuplicatesRemovedCount { get; init; }
    public int AffectedSalesCount { get; init; }
    public int AffectedReturnsCount { get; init; }
    public int AffectedAmendmentsCount { get; init; }
    public DataRetentionAction ActionApplied { get; init; }
    public int RetentionMonths { get; init; }
    public RetentionArchiveSummary? ArchiveSummary { get; init; }

    public int TotalRetentionAffected =>
        AffectedSalesCount + AffectedReturnsCount + AffectedAmendmentsCount;
}
