using LedgerAndroid.Src.Models;

namespace LedgerAndroid.Src.Services;

public interface ICloudHubService
{
    bool IsConfigured { get; }

    Task<CloudHubConfig> LoadConfigAsync();
    Task<OperationResult> SaveConfigAsync(string hubUrl, string? newApiKey);
    Task<CloudPingResult> TestConnectionAsync(CancellationToken ct = default);

    Task<CloudWorkbookFetchResult> FetchLatestWorkbookAsync(string? knownVersion = null, CancellationToken ct = default);
    Task<CloudWorkbookUploadResult> UploadWorkbookAsync(
        Stream excelStream,
        string fileName,
        bool replaceExisting = false,
        IReadOnlyList<string>? bakedDeltaIds = null,
        CancellationToken ct = default);

    Task<CloudUsersSyncResult> PullUsersAsync(CancellationToken ct = default);
    Task<CloudUsersSyncResult> MergeUsersAsync(IReadOnlyList<User> localUsers, CancellationToken ct = default);

    Task<CloudDeltasResult> GetDeltasAsync(string? workbookVersion = null, CancellationToken ct = default);
    Task<CloudDeltasResult> PushDeltasAsync(IReadOnlyList<CentralDeltaRecord> deltas, string? workbookVersion = null, CancellationToken ct = default);

    Task<CloudPartyRulesResult> GetPartyRulesAsync(CancellationToken ct = default);
    Task<CloudPartyRulesResult> SavePartyRulesAsync(PartyRuleBook rules, CancellationToken ct = default);

    Task<CloudRetentionPolicyResult> GetRetentionPolicyAsync(CancellationToken ct = default);
    Task<CloudRetentionPolicyResult> SaveRetentionPolicyAsync(DataRetentionPolicy policy, CancellationToken ct = default);

    Task<CloudArchiveResult> GetRetentionArchiveAsync(CancellationToken ct = default);
    Task<OperationResult> SaveRetentionArchiveAsync(byte[] gzipBytes, CancellationToken ct = default);

    Task<CloudBillImagesIndexResult> GetBillImagesIndexAsync(CancellationToken ct = default);
    Task<CloudBillImageUploadResult> UploadBillImageAsync(BillImageAttachment metadata, byte[] compressedBytes, CancellationToken ct = default);
    Task<CloudBillImageFetchResult> GetBillImageAsync(string imageId, string? driveFileId = null, CancellationToken ct = default);
    Task<OperationResult> DeleteBillImageAsync(string imageId, string? driveFileId = null, CancellationToken ct = default);

    Task<OperationResult> SendVerificationCodeAsync(string toEmail, string recipientName, string code, CancellationToken ct = default);
}
