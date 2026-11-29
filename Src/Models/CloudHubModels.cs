namespace LedgerAndroid.Src.Models;

public static class DeltaKind
{
    public const string AddSale = "AddSale";
    public const string UpdatePayment = "UpdatePayment";
    public const string UpdateDocuments = "UpdateDocuments";
    public const string AddReturn = "AddReturn";
    public const string AddAmendment = "AddAmendment";
    public const string AddParty = "AddParty";
    public const string AddSalesperson = "AddSalesperson";
}

public sealed class CentralDeltaRecord
{
    public string Id { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string? WorkbookVersion { get; set; }
    public Sale? Sale { get; set; }
    public Return? Return { get; set; }
    public Amendment? Amendment { get; set; }
    public Party? Party { get; set; }
    public Salesperson? Salesperson { get; set; }
    public string? BillRefNo { get; set; }
    public DateTime? BillDate { get; set; }
    public PaymentStatus? PaymentStatus { get; set; }
    public decimal? PaymentAmount { get; set; }
    public DateTime? PaymentDate { get; set; }
    public DeliveryStatus? DeliveryStatus { get; set; }
    public string? PoNumber { get; set; }
    public string? GrnNumber { get; set; }
    public DateTime? GrnDate { get; set; }
    public decimal? GrnAmount { get; set; }
}

public sealed class CloudHubConfig
{
    public string HubUrl { get; init; } = string.Empty;
    public bool HasSavedApiKey { get; init; }
    public bool IsConfigured { get; init; }
}

public sealed class CloudPingResult
{
    public bool Success { get; init; }
    public string? FolderName { get; init; }
    public string? FileName { get; init; }
    public string? Version { get; init; }
    public DateTime? UpdatedUtc { get; init; }
    public long SizeBytes { get; init; }
    public int UsersCount { get; init; }
    public int DeltasCount { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class CloudWorkbookFetchResult : IDisposable
{
    public bool Success { get; init; }
    public bool Unchanged { get; init; }
    public string? FileName { get; init; }
    public string? Version { get; init; }
    public DateTime? UpdatedUtc { get; init; }
    public MemoryStream? WorkbookStream { get; init; }
    public string? ErrorMessage { get; init; }

    public void Dispose()
    {
        WorkbookStream?.Dispose();
    }
}

public sealed class CloudWorkbookUploadResult
{
    public bool Success { get; init; }
    public string? FileName { get; init; }
    public string? Version { get; init; }
    public DateTime? UpdatedUtc { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class CloudUsersSyncResult
{
    public bool Success { get; init; }
    public List<User> Users { get; init; } = new();
    public string? ErrorMessage { get; init; }
}

public sealed class CloudDeltasResult
{
    public bool Success { get; init; }
    public List<CentralDeltaRecord> Deltas { get; init; } = new();
    public string? ErrorMessage { get; init; }
}

public sealed class CloudPartyRulesResult
{
    public bool Success { get; init; }
    public PartyRuleBook? Rules { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class CloudRetentionPolicyResult
{
    public bool Success { get; init; }
    public DataRetentionPolicy? Policy { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class CloudArchiveResult
{
    public bool Success { get; init; }
    public bool HasArchive { get; init; }
    public byte[]? ArchiveGzipBytes { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class CloudBillImagesIndexResult
{
    public bool Success { get; init; }
    public List<BillImageAttachment> Images { get; init; } = new();
    public string? ErrorMessage { get; init; }
}

public sealed class CloudBillImageUploadResult
{
    public bool Success { get; init; }
    public BillImageAttachment? Image { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class CloudBillImageFetchResult
{
    public bool Success { get; init; }
    public byte[]? CompressedBytes { get; init; }
    public string? ErrorMessage { get; init; }
}
