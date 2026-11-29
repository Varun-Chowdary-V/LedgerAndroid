using System.Net.Http;
using System.Text;
using System.Text.Json;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.Services;

/// <summary>
/// Talks to the centralized Google Apps Script Web App backing Google Drive (.xlsx + JSON state)
/// and Gmail OTP delivery so all Android devices share one source of truth without shipping
/// Google credentials inside the APK.
/// </summary>
public sealed class CloudHubService : ICloudHubService
{
    private const string HubUrlPrefKey = "cloud_hub_url";
    private const string HasSavedKeyPrefKey = "cloud_hub_has_key";
    private const string ApiKeySecureKey = "cloud_hub_api_key";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private string? _cachedApiKey;

    public CloudHubService()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true
        };
        _httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(50)
        };
    }

    public bool IsConfigured
    {
        get
        {
            var url = GetEffectiveHubUrl();
            if (!IsValidHubUrl(url))
                return false;

            return Preferences.Default.Get(HasSavedKeyPrefKey, false)
                   || !string.IsNullOrWhiteSpace(_cachedApiKey)
                   || !string.IsNullOrWhiteSpace(BuildConfig.CloudHubApiKey);
        }
    }

    public async Task<CloudHubConfig> LoadConfigAsync()
    {
        var url = GetEffectiveHubUrl();
        var apiKey = await GetEffectiveApiKeyAsync();
        var hasKey = !string.IsNullOrWhiteSpace(apiKey);
        if (hasKey && !Preferences.Default.Get(HasSavedKeyPrefKey, false))
            Preferences.Default.Set(HasSavedKeyPrefKey, true);

        return new CloudHubConfig
        {
            HubUrl = url,
            HasSavedApiKey = hasKey,
            IsConfigured = IsValidHubUrl(url) && hasKey
        };
    }

    public async Task<OperationResult> SaveConfigAsync(string hubUrl, string? newApiKey)
    {
        var trimmedUrl = hubUrl?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedUrl))
        {
            Preferences.Default.Remove(HubUrlPrefKey);
            Preferences.Default.Set(HasSavedKeyPrefKey, false);
            _cachedApiKey = null;
            try
            {
                SecureStorage.Default.Remove(ApiKeySecureKey);
                Preferences.Default.Remove(ApiKeySecureKey);
            }
            catch (Exception ex)
            {
                Logger.Warning($"Failed clearing cloud hub key: {ex.Message}");
            }

            return OperationResult.Ok("Central Hub cleared. App will use local device mode.");
        }

        if (!IsValidHubUrl(trimmedUrl))
            return OperationResult.Fail("Enter a valid HTTPS Apps Script Web App URL (starting with https://).");

        var existingKey = string.IsNullOrWhiteSpace(newApiKey) ? await GetEffectiveApiKeyAsync() : newApiKey.Trim();
        if (string.IsNullOrWhiteSpace(existingKey))
            return OperationResult.Fail("Sync Secret Key is required.");

        Preferences.Default.Set(HubUrlPrefKey, trimmedUrl);
        if (!string.IsNullOrWhiteSpace(newApiKey))
        {
            var cleanKey = newApiKey.Trim();
            _cachedApiKey = cleanKey;
            Preferences.Default.Set(HasSavedKeyPrefKey, true);

            try
            {
                await SecureStorage.Default.SetAsync(ApiKeySecureKey, cleanKey);
            }
            catch (Exception ex)
            {
                Logger.Warning($"SecureStorage fallback for cloud hub key: {ex.Message}");
                Preferences.Default.Set(ApiKeySecureKey, cleanKey);
            }
        }
        else if (!string.IsNullOrWhiteSpace(existingKey))
        {
            Preferences.Default.Set(HasSavedKeyPrefKey, true);
        }

        return OperationResult.Ok("Central Hub settings saved.");
    }

    public async Task<CloudPingResult> TestConnectionAsync(CancellationToken ct = default)
    {
        var response = await PostAsync<PingResponse>(new Dictionary<string, object?> { ["action"] = "ping" }, ct);
        if (response == null || !response.Ok)
        {
            return new CloudPingResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Unable to reach Central Hub."
            };
        }

        return new CloudPingResult
        {
            Success = true,
            FolderName = response.FolderName,
            FileName = response.FileName,
            Version = response.Version,
            UpdatedUtc = ParseUtc(response.UpdatedUtc),
            SizeBytes = response.SizeBytes,
            UsersCount = response.UsersCount,
            DeltasCount = response.DeltasCount
        };
    }

    public async Task<CloudWorkbookFetchResult> FetchLatestWorkbookAsync(string? knownVersion = null, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["action"] = "getWorkbook",
            ["ifNoneMatchVersion"] = string.IsNullOrWhiteSpace(knownVersion) ? null : knownVersion.Trim()
        };

        var response = await PostAsync<WorkbookFetchResponse>(payload, ct);
        if (response == null || !response.Ok)
        {
            return new CloudWorkbookFetchResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Could not fetch workbook from Central Hub."
            };
        }

        if (response.Unchanged)
        {
            return new CloudWorkbookFetchResult
            {
                Success = true,
                Unchanged = true,
                FileName = response.FileName,
                Version = response.Version,
                UpdatedUtc = ParseUtc(response.UpdatedUtc)
            };
        }

        if (string.IsNullOrWhiteSpace(response.Base64))
        {
            return new CloudWorkbookFetchResult
            {
                Success = false,
                ErrorMessage = "Central Hub returned an empty workbook file."
            };
        }

        try
        {
            var bytes = Convert.FromBase64String(response.Base64);
            var ms = new MemoryStream(bytes);
            ms.Position = 0;

            return new CloudWorkbookFetchResult
            {
                Success = true,
                Unchanged = false,
                FileName = response.FileName,
                Version = response.Version,
                UpdatedUtc = ParseUtc(response.UpdatedUtc),
                WorkbookStream = ms
            };
        }
        catch (FormatException)
        {
            return new CloudWorkbookFetchResult
            {
                Success = false,
                ErrorMessage = "Central Hub returned corrupted workbook data."
            };
        }
    }

    public async Task<CloudWorkbookUploadResult> UploadWorkbookAsync(
        Stream excelStream,
        string fileName,
        bool replaceExisting = false,
        IReadOnlyList<string>? bakedDeltaIds = null,
        CancellationToken ct = default)
    {
        if (excelStream == null)
        {
            return new CloudWorkbookUploadResult
            {
                Success = false,
                ErrorMessage = "Workbook stream is empty."
            };
        }

        byte[] bytes;
        if (excelStream is MemoryStream existingMs)
        {
            bytes = existingMs.ToArray();
        }
        else
        {
            using var copy = new MemoryStream();
            await excelStream.CopyToAsync(copy, ct);
            bytes = copy.ToArray();
        }

        var payload = new Dictionary<string, object?>
        {
            ["action"] = "uploadWorkbook",
            ["fileName"] = fileName.Trim(),
            ["base64"] = Convert.ToBase64String(bytes),
            ["replaceDeltas"] = replaceExisting,
            ["bakedDeltaIds"] = bakedDeltaIds ?? Array.Empty<string>()
        };

        var response = await PostAsync<WorkbookUploadResponse>(payload, ct);
        if (response == null || !response.Ok)
        {
            return new CloudWorkbookUploadResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Failed to upload workbook to Google Drive Hub."
            };
        }

        return new CloudWorkbookUploadResult
        {
            Success = true,
            FileName = response.FileName ?? fileName.Trim(),
            Version = response.Version,
            UpdatedUtc = ParseUtc(response.UpdatedUtc)
        };
    }

    public async Task<CloudUsersSyncResult> PullUsersAsync(CancellationToken ct = default)
    {
        var response = await PostAsync<UsersSyncResponse>(new Dictionary<string, object?> { ["action"] = "getUsers" }, ct);
        if (response == null || !response.Ok)
        {
            return new CloudUsersSyncResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Failed to read user accounts from Central Hub."
            };
        }

        return new CloudUsersSyncResult
        {
            Success = true,
            Users = response.Users ?? new List<User>()
        };
    }

    public async Task<CloudUsersSyncResult> MergeUsersAsync(IReadOnlyList<User> localUsers, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["action"] = "syncUsers",
            ["users"] = localUsers ?? Array.Empty<User>()
        };

        var response = await PostAsync<UsersSyncResponse>(payload, ct);
        if (response == null || !response.Ok)
        {
            return new CloudUsersSyncResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Failed to sync user accounts with Central Hub."
            };
        }

        return new CloudUsersSyncResult
        {
            Success = true,
            Users = response.Users ?? new List<User>()
        };
    }

    public async Task<CloudDeltasResult> GetDeltasAsync(string? workbookVersion = null, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["action"] = "getDeltas",
            ["workbookVersion"] = string.IsNullOrWhiteSpace(workbookVersion) ? null : workbookVersion.Trim()
        };

        var response = await PostAsync<DeltasResponse>(payload, ct);
        if (response == null || !response.Ok)
        {
            return new CloudDeltasResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Failed to load mobile updates from Central Hub."
            };
        }

        return new CloudDeltasResult
        {
            Success = true,
            Deltas = response.Deltas ?? new List<CentralDeltaRecord>()
        };
    }

    public async Task<CloudDeltasResult> PushDeltasAsync(IReadOnlyList<CentralDeltaRecord> deltas, string? workbookVersion = null, CancellationToken ct = default)
    {
        if (deltas == null || deltas.Count == 0)
            return new CloudDeltasResult { Success = true, Deltas = new List<CentralDeltaRecord>() };

        var payload = new Dictionary<string, object?>
        {
            ["action"] = "pushDeltas",
            ["workbookVersion"] = string.IsNullOrWhiteSpace(workbookVersion) ? null : workbookVersion.Trim(),
            ["deltas"] = deltas
        };

        var response = await PostAsync<DeltasResponse>(payload, ct);
        if (response == null || !response.Ok)
        {
            return new CloudDeltasResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Failed to push update to Central Hub."
            };
        }

        return new CloudDeltasResult
        {
            Success = true,
            Deltas = response.Deltas ?? new List<CentralDeltaRecord>()
        };
    }

    public async Task<OperationResult> SendVerificationCodeAsync(string toEmail, string recipientName, string code, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(toEmail) || !toEmail.Contains('@') || !toEmail.Contains('.'))
            return OperationResult.Fail("This account does not have a valid email address.");

        var payload = new Dictionary<string, object?>
        {
            ["action"] = "sendOtp",
            ["toEmail"] = toEmail.Trim(),
            ["recipientName"] = string.IsNullOrWhiteSpace(recipientName) ? toEmail.Trim() : recipientName.Trim(),
            ["code"] = code
        };

        var response = await PostAsync<BaseHubResponse>(payload, ct);
        if (response == null)
            return OperationResult.Fail("No response from Central Hub while sending verification email.");

        return response.Ok
            ? OperationResult.Ok(string.IsNullOrWhiteSpace(response.Message) ? "Verification code sent to your email." : response.Message)
            : OperationResult.Fail(response.Error ?? "Central Hub failed to send verification email.");
    }

    public async Task<CloudPartyRulesResult> GetPartyRulesAsync(CancellationToken ct = default)
    {
        var response = await PostAsync<PartyRulesResponse>(new Dictionary<string, object?> { ["action"] = "getPartyRules" }, ct);
        if (response == null || !response.Ok)
        {
            return new CloudPartyRulesResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Failed to read party PO/GRN rules from Central Hub."
            };
        }

        return new CloudPartyRulesResult
        {
            Success = true,
            Rules = response.Rules
        };
    }

    public async Task<CloudPartyRulesResult> SavePartyRulesAsync(PartyRuleBook rules, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["action"] = "savePartyRules",
            ["rules"] = rules
        };

        var response = await PostAsync<PartyRulesResponse>(payload, ct);
        if (response == null || !response.Ok)
        {
            return new CloudPartyRulesResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Failed to save party PO/GRN rules to Central Hub."
            };
        }

        return new CloudPartyRulesResult
        {
            Success = true,
            Rules = response.Rules ?? rules
        };
    }

    public async Task<CloudRetentionPolicyResult> GetRetentionPolicyAsync(CancellationToken ct = default)
    {
        var response = await PostAsync<RetentionPolicyResponse>(new Dictionary<string, object?> { ["action"] = "getRetentionPolicy" }, ct);
        if (response == null || !response.Ok)
        {
            return new CloudRetentionPolicyResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Failed to read retention policy from Central Hub."
            };
        }

        return new CloudRetentionPolicyResult
        {
            Success = true,
            Policy = response.Policy
        };
    }

    public async Task<CloudRetentionPolicyResult> SaveRetentionPolicyAsync(DataRetentionPolicy policy, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["action"] = "saveRetentionPolicy",
            ["policy"] = policy
        };

        var response = await PostAsync<RetentionPolicyResponse>(payload, ct);
        if (response == null || !response.Ok)
        {
            return new CloudRetentionPolicyResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Failed to save retention policy to Central Hub."
            };
        }

        return new CloudRetentionPolicyResult
        {
            Success = true,
            Policy = response.Policy ?? policy
        };
    }

    public async Task<CloudArchiveResult> GetRetentionArchiveAsync(CancellationToken ct = default)
    {
        var response = await PostAsync<RetentionArchiveResponse>(new Dictionary<string, object?> { ["action"] = "getRetentionArchive" }, ct);
        if (response == null || !response.Ok)
        {
            return new CloudArchiveResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Failed to read compressed archive from Central Hub."
            };
        }

        if (!response.HasArchive || string.IsNullOrWhiteSpace(response.Base64))
        {
            return new CloudArchiveResult
            {
                Success = true,
                HasArchive = false
            };
        }

        try
        {
            return new CloudArchiveResult
            {
                Success = true,
                HasArchive = true,
                ArchiveGzipBytes = Convert.FromBase64String(response.Base64)
            };
        }
        catch (FormatException)
        {
            return new CloudArchiveResult
            {
                Success = false,
                ErrorMessage = "Central Hub archive payload was corrupted."
            };
        }
    }

    public async Task<OperationResult> SaveRetentionArchiveAsync(byte[] gzipBytes, CancellationToken ct = default)
    {
        if (gzipBytes == null || gzipBytes.Length == 0)
            return OperationResult.Fail("Archive data is empty.");

        var payload = new Dictionary<string, object?>
        {
            ["action"] = "saveRetentionArchive",
            ["base64"] = Convert.ToBase64String(gzipBytes)
        };

        var response = await PostAsync<BaseHubResponse>(payload, ct);
        if (response == null || !response.Ok)
            return OperationResult.Fail(response?.Error ?? "Failed to save compressed archive to Central Hub.");

        return OperationResult.Ok("Compressed archive saved to Central Hub.");
    }

    public async Task<CloudBillImagesIndexResult> GetBillImagesIndexAsync(CancellationToken ct = default)
    {
        var response = await PostAsync<BillImagesIndexResponse>(new Dictionary<string, object?> { ["action"] = "getBillImagesIndex" }, ct);
        if (response == null || !response.Ok)
        {
            return new CloudBillImagesIndexResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Failed to load bill image index from Central Hub."
            };
        }

        return new CloudBillImagesIndexResult
        {
            Success = true,
            Images = response.Images ?? new List<BillImageAttachment>()
        };
    }

    public async Task<CloudBillImageUploadResult> UploadBillImageAsync(BillImageAttachment metadata, byte[] compressedBytes, CancellationToken ct = default)
    {
        if (metadata == null || string.IsNullOrWhiteSpace(metadata.Id) || compressedBytes == null || compressedBytes.Length == 0)
        {
            return new CloudBillImageUploadResult
            {
                Success = false,
                ErrorMessage = "Compressed bill image payload is invalid."
            };
        }

        var payload = new Dictionary<string, object?>
        {
            ["action"] = "uploadBillImage",
            ["metadata"] = metadata,
            ["base64"] = Convert.ToBase64String(compressedBytes)
        };

        var response = await PostAsync<BillImageUploadResponse>(payload, ct);
        if (response == null || !response.Ok)
        {
            return new CloudBillImageUploadResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Failed to upload compressed bill image to Central Hub."
            };
        }

        return new CloudBillImageUploadResult
        {
            Success = true,
            Image = response.Image ?? metadata
        };
    }

    public async Task<CloudBillImageFetchResult> GetBillImageAsync(string imageId, string? driveFileId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(imageId))
        {
            return new CloudBillImageFetchResult
            {
                Success = false,
                ErrorMessage = "Image ID is required."
            };
        }

        var payload = new Dictionary<string, object?>
        {
            ["action"] = "getBillImage",
            ["imageId"] = imageId.Trim(),
            ["driveFileId"] = string.IsNullOrWhiteSpace(driveFileId) ? null : driveFileId.Trim()
        };

        var response = await PostAsync<BillImageFetchResponse>(payload, ct);
        if (response == null || !response.Ok || string.IsNullOrWhiteSpace(response.Base64))
        {
            return new CloudBillImageFetchResult
            {
                Success = false,
                ErrorMessage = response?.Error ?? "Could not fetch compressed image from Central Hub."
            };
        }

        try
        {
            return new CloudBillImageFetchResult
            {
                Success = true,
                CompressedBytes = Convert.FromBase64String(response.Base64)
            };
        }
        catch (FormatException)
        {
            return new CloudBillImageFetchResult
            {
                Success = false,
                ErrorMessage = "Compressed image payload from Central Hub was corrupted."
            };
        }
    }

    public async Task<OperationResult> DeleteBillImageAsync(string imageId, string? driveFileId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(imageId))
            return OperationResult.Fail("Image ID is required.");

        var payload = new Dictionary<string, object?>
        {
            ["action"] = "deleteBillImage",
            ["imageId"] = imageId.Trim(),
            ["driveFileId"] = string.IsNullOrWhiteSpace(driveFileId) ? null : driveFileId.Trim()
        };

        var response = await PostAsync<BaseHubResponse>(payload, ct);
        if (response == null || !response.Ok)
            return OperationResult.Fail(response?.Error ?? "Failed to remove bill image from Central Hub.");

        return OperationResult.Ok("Bill image removed from Central Hub.");
    }

    private async Task<T?> PostAsync<T>(Dictionary<string, object?> payload, CancellationToken ct) where T : BaseHubResponse, new()
    {
        var hubUrl = GetEffectiveHubUrl();
        var apiKey = await GetEffectiveApiKeyAsync();

        if (!IsValidHubUrl(hubUrl) || string.IsNullOrWhiteSpace(apiKey))
        {
            return new T
            {
                Ok = false,
                Error = "Central Hub is not configured. Ask an Admin to set the Google Drive Hub URL and Sync Key in Settings."
            };
        }

        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
        {
            return new T
            {
                Ok = false,
                Error = "No internet connection. Please connect to the internet and try again."
            };
        }

        try
        {
            payload["key"] = apiKey;
            var json = JsonSerializer.Serialize(payload, JsonOptions);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await _httpClient.PostAsync(hubUrl, content, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                return new T
                {
                    Ok = false,
                    Error = $"Central Hub returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase})."
                };
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                return new T
                {
                    Ok = false,
                    Error = "Central Hub returned an empty response."
                };
            }

            var trimmed = body.TrimStart();
            if (trimmed.StartsWith("<", StringComparison.Ordinal))
            {
                return new T
                {
                    Ok = false,
                    Error = "Central Hub returned HTML instead of JSON. Verify Apps Script is deployed with access 'Anyone' and 'Execute as: Me'."
                };
            }

            var parsed = JsonSerializer.Deserialize<T>(body, JsonOptions);
            return parsed ?? new T
            {
                Ok = false,
                Error = "Unable to parse Central Hub response."
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new T
            {
                Ok = false,
                Error = "Central Hub request timed out. Check your internet connection and try again."
            };
        }
        catch (HttpRequestException ex)
        {
            Logger.Error("Central Hub HTTP error", ex);
            return new T
            {
                Ok = false,
                Error = $"Could not reach Central Hub: {ex.Message}"
            };
        }
        catch (Exception ex)
        {
            Logger.Error("Central Hub unexpected error", ex);
            return new T
            {
                Ok = false,
                Error = $"Central Hub sync error: {ex.Message}"
            };
        }
    }

    private string GetEffectiveHubUrl()
    {
        var pref = Preferences.Default.Get(HubUrlPrefKey, string.Empty);
        return !string.IsNullOrWhiteSpace(pref) ? pref.Trim() : BuildConfig.CloudHubUrl.Trim();
    }

    private async Task<string> GetEffectiveApiKeyAsync()
    {
        if (!string.IsNullOrWhiteSpace(_cachedApiKey))
            return _cachedApiKey;

        string key = string.Empty;
        try
        {
            key = await SecureStorage.Default.GetAsync(ApiKeySecureKey) ?? string.Empty;
        }
        catch (Exception ex)
        {
            Logger.Warning($"SecureStorage read fallback for cloud hub key: {ex.Message}");
            key = Preferences.Default.Get(ApiKeySecureKey, string.Empty);
        }

        if (string.IsNullOrWhiteSpace(key))
            key = Preferences.Default.Get(ApiKeySecureKey, string.Empty);

        if (string.IsNullOrWhiteSpace(key))
            key = BuildConfig.CloudHubApiKey;

        key = key?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(key))
            _cachedApiKey = key;

        return key;
    }

    private static bool IsValidHubUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static DateTime? ParseUtc(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        return DateTime.TryParse(
            raw,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
            out var dt)
            ? dt
            : null;
    }

    private class BaseHubResponse
    {
        public bool Ok { get; set; }
        public string? Error { get; set; }
        public string? Message { get; set; }
    }

    private sealed class PingResponse : BaseHubResponse
    {
        public string? FolderName { get; set; }
        public string? FileName { get; set; }
        public string? Version { get; set; }
        public string? UpdatedUtc { get; set; }
        public long SizeBytes { get; set; }
        public int UsersCount { get; set; }
        public int DeltasCount { get; set; }
    }

    private sealed class WorkbookFetchResponse : BaseHubResponse
    {
        public bool Unchanged { get; set; }
        public string? FileName { get; set; }
        public string? Version { get; set; }
        public string? UpdatedUtc { get; set; }
        public string? Base64 { get; set; }
    }

    private sealed class WorkbookUploadResponse : BaseHubResponse
    {
        public string? FileName { get; set; }
        public string? Version { get; set; }
        public string? UpdatedUtc { get; set; }
    }

    private sealed class UsersSyncResponse : BaseHubResponse
    {
        public List<User>? Users { get; set; }
    }

    private sealed class DeltasResponse : BaseHubResponse
    {
        public List<CentralDeltaRecord>? Deltas { get; set; }
    }

    private sealed class PartyRulesResponse : BaseHubResponse
    {
        public PartyRuleBook? Rules { get; set; }
    }

    private sealed class RetentionPolicyResponse : BaseHubResponse
    {
        public DataRetentionPolicy? Policy { get; set; }
    }

    private sealed class RetentionArchiveResponse : BaseHubResponse
    {
        public bool HasArchive { get; set; }
        public string? Base64 { get; set; }
    }

    private sealed class BillImagesIndexResponse : BaseHubResponse
    {
        public List<BillImageAttachment>? Images { get; set; }
    }

    private sealed class BillImageUploadResponse : BaseHubResponse
    {
        public BillImageAttachment? Image { get; set; }
    }

    private sealed class BillImageFetchResponse : BaseHubResponse
    {
        public string? Base64 { get; set; }
    }
}
