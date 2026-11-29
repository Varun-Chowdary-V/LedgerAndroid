namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;

public sealed record AuthAttemptResult(bool Success, User? User = null, string? ErrorMessage = null);

public interface IAuthService
{
    long DataVersion => 0;
    Task<User?> AuthenticateAsync(string username, string password, CancellationToken ct = default);
    Task<AuthAttemptResult> AuthenticateDetailedAsync(string username, string password, CancellationToken ct = default);
    Task<bool> VerifyPasswordAsync(string password, string hash, string salt, CancellationToken ct = default);
    Task<IReadOnlyList<User>> GetAllUsersAsync(CancellationToken ct = default);
    Task<int> EnsureSalespersonAccountsAsync(IEnumerable<Salesperson> salespeople, CancellationToken ct = default);
    Task<OperationResult> SetUserActiveAsync(string username, bool isActive, string? actingUsername = null, CancellationToken ct = default);
    Task<OperationResult> SyncWithCloudAsync(CancellationToken ct = default);
    Task<User?> GetUserAsync(string username, CancellationToken ct = default);
    Task<User?> FindUserForRecoveryAsync(string identifier, CancellationToken ct = default);
    Task<bool> VerifySecurityAnswerAsync(string username, string answer, CancellationToken ct = default);
    Task<OperationResult> UpdateProfileAsync(
        string currentUsername,
        string newUsername,
        string fullName,
        string email,
        string phone,
        string? securityQuestion = null,
        string? securityAnswer = null,
        CancellationToken ct = default);
    Task<OperationResult> AdminUpdateUserProfileAsync(
        string currentUsername,
        string newUsername,
        Role newRole,
        string? linkedSalespersonId,
        string fullName,
        string email,
        string phone,
        string? securityQuestion = null,
        string? securityAnswer = null,
        string? actingUsername = null,
        CancellationToken ct = default);
    Task<OperationResult> ChangePasswordAsync(
        string username,
        string currentPassword,
        string newPassword,
        CancellationToken ct = default);
    Task<OperationResult> ResetPasswordAsync(
        string username,
        string newPassword,
        CancellationToken ct = default);
    Task<OperationResult> CreateOrUpdateUserAsync(
        string username,
        Role role,
        string password,
        string? linkedSalespersonId,
        string fullName,
        string email,
        string phone,
        string? securityQuestion = null,
        string? securityAnswer = null,
        string? actingUsername = null,
        CancellationToken ct = default);
}