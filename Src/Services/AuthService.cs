namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;
using System.Security.Cryptography;
using System.Text.Json;

public sealed class AuthService : IAuthService
{
    public static readonly DateTime BaselineProvisionedUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private const string StoreFileName = "users_store.json";
    private const string LegacyDefaultSalesPassword = "Sales@123";
    private const int MinPasswordLength = 6;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly User[] _seedUsers;
    private readonly IReadOnlyList<Salesperson> _seedSalespeople;
    private readonly ICloudHubService? _cloudHub;
    private readonly string _storePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<User>? _users;
    private long _dataVersion;
    private DateTime _lastCloudPullUtc = DateTime.MinValue;
    private DateTime _lastCloudPullAttemptUtc = DateTime.MinValue;
    private int _backgroundSyncRunning;

    public long DataVersion => Interlocked.Read(ref _dataVersion);

    public AuthService(User[] users, IEnumerable<Salesperson>? seedSalespeople = null, ICloudHubService? cloudHub = null)
    {
        _seedUsers = users ?? Array.Empty<User>();
        _seedSalespeople = seedSalespeople?.ToList() ?? new List<Salesperson>();
        _cloudHub = cloudHub;
        _storePath = Path.Combine(FileSystem.AppDataDirectory, StoreFileName);
    }

    public async Task<User?> AuthenticateAsync(string username, string password, CancellationToken ct = default)
    {
        var result = await AuthenticateDetailedAsync(username, password, ct);
        return result.Success ? result.User : null;
    }

    public async Task<AuthAttemptResult> AuthenticateDetailedAsync(string username, string password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
            return new AuthAttemptResult(false, ErrorMessage: "Please enter both username and password.");

        await TrySyncBeforeReadAsync(forcePull: true, ct);

        await _gate.WaitAsync(ct);
        try
        {
            var users = await LoadUsersLockedAsync(ct);
            var trimmed = username.Trim();
            var user = users.FirstOrDefault(u => u.Username.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            if (user == null)
                return new AuthAttemptResult(false, ErrorMessage: "Invalid username or password");

            var valid = await Task.Run(() => VerifySecret(password, user.PasswordHash, user.Salt), ct);
            if (!valid)
                return new AuthAttemptResult(false, ErrorMessage: "Invalid username or password");

            if (!user.IsActive)
                return new AuthAttemptResult(false, ErrorMessage: "This account is inactive and cannot sign in. Contact Admin.");

            return new AuthAttemptResult(true, User: CloneUser(user));
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<bool> VerifyPasswordAsync(string password, string hash, string salt, CancellationToken ct = default)
        => Task.Run(() => VerifySecret(password, hash, salt), ct);

    public async Task<IReadOnlyList<User>> GetAllUsersAsync(CancellationToken ct = default)
    {
        await TrySyncBeforeReadAsync(forcePull: false, ct);

        await _gate.WaitAsync(ct);
        try
        {
            var users = await LoadUsersLockedAsync(ct);
            return users
                .OrderBy(u => u.Role)
                .ThenBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(CloneUser)
                .ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<int> EnsureSalespersonAccountsAsync(IEnumerable<Salesperson> salespeople, CancellationToken ct = default)
    {
        if (salespeople == null)
            return 0;

        var list = salespeople
            .Where(sp => sp != null && !sp.IsAdminOnly && IdGenerator.IsValidSalespersonId(sp.Id))
            .ToList();
        if (list.Count == 0)
            return 0;

        int added;
        await _gate.WaitAsync(ct);
        try
        {
            var users = await LoadUsersLockedAsync(ct);
            added = await ProvisionSalespersonAccountsLockedAsync(users, list, ct);
            if (added > 0)
            {
                await SaveUsersLockedAsync(users, ct);
                Preferences.Default.Set(Constants.UsersPendingSyncPrefKey, true);
            }
        }
        finally
        {
            _gate.Release();
        }

        if (added > 0)
            await TrySyncAfterWriteAsync(ct);

        return added;
    }

    public async Task<OperationResult> SetUserActiveAsync(
        string username,
        bool isActive,
        string? actingUsername = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username))
            return OperationResult.Fail("User not specified.");

        string targetUsername;
        await _gate.WaitAsync(ct);
        try
        {
            var users = await LoadUsersLockedAsync(ct);
            var actor = !string.IsNullOrWhiteSpace(actingUsername)
                ? users.FirstOrDefault(u => u.Username.Equals(actingUsername.Trim(), StringComparison.OrdinalIgnoreCase))
                : null;
            if (actor == null || !actor.IsActive || actor.Role != Role.Admin)
                return OperationResult.Fail("Only an active Admin can deactivate or reactivate accounts.");

            var target = users.FirstOrDefault(u => u.Username.Equals(username.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target == null)
                return OperationResult.Fail("User account could not be found.");

            if (!isActive && target.Username.Equals(actor.Username, StringComparison.OrdinalIgnoreCase))
                return OperationResult.Fail("You cannot deactivate your own Admin account while signed in.");

            if (!isActive && target.Role == Role.Admin &&
                users.Count(u => u.Role == Role.Admin && u.IsActive && !ReferenceEquals(u, target)) == 0)
            {
                return OperationResult.Fail("At least one active Admin account must remain.");
            }

            target.IsActive = isActive;
            target.UpdatedAt = DateTime.UtcNow;
            targetUsername = target.Username;

            await SaveUsersLockedAsync(users, ct);
            Preferences.Default.Set(Constants.UsersPendingSyncPrefKey, true);
        }
        finally
        {
            _gate.Release();
        }

        await TrySyncAfterWriteAsync(ct);
        return OperationResult.Ok(isActive
            ? $"Account '@{targetUsername}' reactivated."
            : $"Account '@{targetUsername}' marked inactive (all transactions preserved; login disabled).");
    }

    public Task<OperationResult> SyncWithCloudAsync(CancellationToken ct = default)
        => SyncUsersInternalAsync(pushLocalChanges: true, ct);

    public async Task<User?> GetUserAsync(string username, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username))
            return null;

        await TrySyncBeforeReadAsync(forcePull: false, ct);

        await _gate.WaitAsync(ct);
        try
        {
            var users = await LoadUsersLockedAsync(ct);
            var user = users.FirstOrDefault(u => u.Username.Equals(username.Trim(), StringComparison.OrdinalIgnoreCase));
            return user != null ? CloneUser(user) : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<User?> FindUserForRecoveryAsync(string identifier, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(identifier))
            return null;

        await TrySyncBeforeReadAsync(forcePull: true, ct);

        await _gate.WaitAsync(ct);
        try
        {
            var users = await LoadUsersLockedAsync(ct);
            var key = identifier.Trim();

            var user = users.FirstOrDefault(u =>
                u.Username.Equals(key, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(u.Email) && u.Email.Equals(key, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(u.Phone) && NormalizePhone(u.Phone).Equals(NormalizePhone(key), StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(u.LinkedSalespersonId) && u.LinkedSalespersonId.Equals(key, StringComparison.OrdinalIgnoreCase)));

            return user != null ? CloneUser(user) : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> VerifySecurityAnswerAsync(string username, string answer, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(answer))
            return false;

        await _gate.WaitAsync(ct);
        try
        {
            var users = await LoadUsersLockedAsync(ct);
            var user = users.FirstOrDefault(u => u.Username.Equals(username.Trim(), StringComparison.OrdinalIgnoreCase));
            if (user == null || string.IsNullOrWhiteSpace(user.SecurityAnswerHash) || string.IsNullOrWhiteSpace(user.SecurityAnswerSalt))
                return false;

            var normalizedAnswer = answer.Trim().ToLowerInvariant();
            return await Task.Run(() => VerifySecret(normalizedAnswer, user.SecurityAnswerHash, user.SecurityAnswerSalt), ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<OperationResult> UpdateProfileAsync(
        string currentUsername,
        string newUsername,
        string fullName,
        string email,
        string phone,
        string? securityQuestion = null,
        string? securityAnswer = null,
        CancellationToken ct = default)
        => ApplyProfileUpdateAsync(
            currentUsername,
            newUsername,
            newRole: null,
            linkedSalespersonId: null,
            updateRoleAndLink: false,
            fullName,
            email,
            phone,
            securityQuestion,
            securityAnswer,
            actingUsername: null,
            ct);

    public Task<OperationResult> AdminUpdateUserProfileAsync(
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
        CancellationToken ct = default)
        => ApplyProfileUpdateAsync(
            currentUsername,
            newUsername,
            newRole,
            linkedSalespersonId,
            updateRoleAndLink: true,
            fullName,
            email,
            phone,
            securityQuestion,
            securityAnswer,
            actingUsername,
            ct);

    private async Task<OperationResult> ApplyProfileUpdateAsync(
        string currentUsername,
        string newUsername,
        Role? newRole,
        string? linkedSalespersonId,
        bool updateRoleAndLink,
        string fullName,
        string email,
        string phone,
        string? securityQuestion,
        string? securityAnswer,
        string? actingUsername,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(currentUsername))
            return OperationResult.Fail("Current user not found.");

        if (string.IsNullOrWhiteSpace(newUsername))
            return OperationResult.Fail("Username is required.");

        if (string.IsNullOrWhiteSpace(fullName))
            return OperationResult.Fail("Full name is required.");

        var normalizedEmail = email?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(normalizedEmail) && (!normalizedEmail.Contains('@') || !normalizedEmail.Contains('.')))
            return OperationResult.Fail("Please enter a valid email address.");

        if (updateRoleAndLink && newRole == Role.Salesperson && !IdGenerator.IsValidSalespersonId(linkedSalespersonId))
            return OperationResult.Fail("Salesman ID must start with 'SMN' followed by numbers (e.g. SMN00008).");

        await _gate.WaitAsync(ct);
        try
        {
            var users = await LoadUsersLockedAsync(ct);
            if (updateRoleAndLink)
            {
                var actor = !string.IsNullOrWhiteSpace(actingUsername)
                    ? users.FirstOrDefault(u => u.Username.Equals(actingUsername.Trim(), StringComparison.OrdinalIgnoreCase))
                    : null;
                if (actor == null || actor.Role != Role.Admin)
                    return OperationResult.Fail("Only an Admin can edit account roles or manage other users.");
            }

            var target = users.FirstOrDefault(u => u.Username.Equals(currentUsername.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target == null)
                return OperationResult.Fail("User account could not be found.");

            var trimmedNewUsername = newUsername.Trim();
            var conflict = users.FirstOrDefault(u =>
                !ReferenceEquals(u, target) &&
                u.Username.Equals(trimmedNewUsername, StringComparison.OrdinalIgnoreCase));
            if (conflict != null)
                return OperationResult.Fail($"Username '{trimmedNewUsername}' is already taken.");

            target.Username = trimmedNewUsername;
            target.FullName = fullName.Trim();
            target.Email = normalizedEmail;
            target.Phone = phone?.Trim() ?? string.Empty;

            if (updateRoleAndLink && newRole.HasValue)
            {
                target.Role = newRole.Value;
                target.LinkedSalespersonId = newRole.Value == Role.Salesperson
                    ? linkedSalespersonId?.Trim().ToUpperInvariant()
                    : null;
            }

            if (!string.IsNullOrWhiteSpace(securityQuestion))
                target.SecurityQuestion = securityQuestion.Trim();

            if (!string.IsNullOrWhiteSpace(securityAnswer))
            {
                var normalizedAnswer = securityAnswer.Trim().ToLowerInvariant();
                var (answerHash, answerSalt) = await Task.Run(() =>
                {
                    var h = HashPassword(normalizedAnswer, out var s);
                    return (h, s);
                }, ct);
                target.SecurityAnswerHash = answerHash;
                target.SecurityAnswerSalt = answerSalt;
            }

            target.UpdatedAt = DateTime.UtcNow;
            await SaveUsersLockedAsync(users, ct);
            Preferences.Default.Set(Constants.UsersPendingSyncPrefKey, true);
        }
        finally
        {
            _gate.Release();
        }

        await TrySyncAfterWriteAsync(ct);
        return OperationResult.Ok("Profile updated successfully.");
    }

    public async Task<OperationResult> ChangePasswordAsync(
        string username,
        string currentPassword,
        string newPassword,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username))
            return OperationResult.Fail("User not specified.");

        if (string.IsNullOrEmpty(currentPassword))
            return OperationResult.Fail("Current password is required.");

        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < MinPasswordLength)
            return OperationResult.Fail($"New password must be at least {MinPasswordLength} characters.");

        if (currentPassword == newPassword)
            return OperationResult.Fail("New password must differ from current password.");

        await _gate.WaitAsync(ct);
        try
        {
            var users = await LoadUsersLockedAsync(ct);
            var target = users.FirstOrDefault(u => u.Username.Equals(username.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target == null)
                return OperationResult.Fail("User account not found.");

            var verified = await Task.Run(() => VerifySecret(currentPassword, target.PasswordHash, target.Salt), ct);
            if (!verified)
                return OperationResult.Fail("Current password is incorrect.");

            var (newHash, newSalt) = await Task.Run(() =>
            {
                var h = HashPassword(newPassword, out var s);
                return (h, s);
            }, ct);
            target.PasswordHash = newHash;
            target.Salt = newSalt;
            target.UpdatedAt = DateTime.UtcNow;

            await SaveUsersLockedAsync(users, ct);
            Preferences.Default.Set(Constants.UsersPendingSyncPrefKey, true);
        }
        finally
        {
            _gate.Release();
        }

        await TrySyncAfterWriteAsync(ct);
        return OperationResult.Ok("Password updated successfully.");
    }

    public async Task<OperationResult> ResetPasswordAsync(
        string username,
        string newPassword,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username))
            return OperationResult.Fail("User not specified.");

        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < MinPasswordLength)
            return OperationResult.Fail($"New password must be at least {MinPasswordLength} characters.");

        string targetUsername;
        await _gate.WaitAsync(ct);
        try
        {
            var users = await LoadUsersLockedAsync(ct);
            var target = users.FirstOrDefault(u => u.Username.Equals(username.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target == null)
                return OperationResult.Fail("User account not found.");

            var (newHash, newSalt) = await Task.Run(() =>
            {
                var h = HashPassword(newPassword, out var s);
                return (h, s);
            }, ct);
            target.PasswordHash = newHash;
            target.Salt = newSalt;
            target.UpdatedAt = DateTime.UtcNow;
            targetUsername = target.Username;

            await SaveUsersLockedAsync(users, ct);
            Preferences.Default.Set(Constants.UsersPendingSyncPrefKey, true);
        }
        finally
        {
            _gate.Release();
        }

        await TrySyncAfterWriteAsync(ct);
        return OperationResult.Ok($"Password reset successfully for '{targetUsername}'.");
    }

    public async Task<OperationResult> CreateOrUpdateUserAsync(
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
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username))
            return OperationResult.Fail("Username is required.");

        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
            return OperationResult.Fail($"Password must be at least {MinPasswordLength} characters.");

        if (role == Role.Salesperson && !IdGenerator.IsValidSalespersonId(linkedSalespersonId))
            return OperationResult.Fail("Salesman ID must start with 'SMN' followed by numbers (e.g. SMN00008).");

        string trimmedUsername = username.Trim();
        await _gate.WaitAsync(ct);
        try
        {
            var users = await LoadUsersLockedAsync(ct);
            if (role == Role.Admin)
            {
                var actor = !string.IsNullOrWhiteSpace(actingUsername)
                    ? users.FirstOrDefault(u => u.Username.Equals(actingUsername.Trim(), StringComparison.OrdinalIgnoreCase))
                    : null;
                if (actor == null || actor.Role != Role.Admin)
                    return OperationResult.Fail("Only an Admin can create another Admin account.");
            }

            if (users.Any(u => u.Username.Equals(trimmedUsername, StringComparison.OrdinalIgnoreCase)))
                return OperationResult.Fail($"Username '{trimmedUsername}' already exists.");

            var (hash, salt, answerHash, answerSalt) = await Task.Run(() =>
            {
                var h = HashPassword(password, out var s);
                var ah = string.Empty;
                var aSalt = string.Empty;
                if (!string.IsNullOrWhiteSpace(securityAnswer))
                    ah = HashPassword(securityAnswer.Trim().ToLowerInvariant(), out aSalt);
                return (h, s, ah, aSalt);
            }, ct);

            users.Add(new User
            {
                Username = trimmedUsername,
                Role = role,
                PasswordHash = hash,
                Salt = salt,
                LinkedSalespersonId = role == Role.Salesperson ? linkedSalespersonId?.Trim().ToUpperInvariant() : null,
                FullName = string.IsNullOrWhiteSpace(fullName) ? trimmedUsername : fullName.Trim(),
                Email = email?.Trim() ?? string.Empty,
                Phone = phone?.Trim() ?? string.Empty,
                SecurityQuestion = string.IsNullOrWhiteSpace(securityQuestion) ? "Default recovery PIN" : securityQuestion.Trim(),
                SecurityAnswerHash = answerHash,
                SecurityAnswerSalt = answerSalt,
                UpdatedAt = DateTime.UtcNow
            });

            await SaveUsersLockedAsync(users, ct);
            Preferences.Default.Set(Constants.UsersPendingSyncPrefKey, true);
        }
        finally
        {
            _gate.Release();
        }

        await TrySyncAfterWriteAsync(ct);
        return OperationResult.Ok($"Account '{trimmedUsername}' created successfully.");
    }

    public static string HashPassword(string password, out string salt)
    {
        salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        return HashPasswordWithSalt(password, salt);
    }

    private async Task<List<User>> LoadUsersLockedAsync(CancellationToken ct)
    {
        if (_users != null)
            return _users;

        List<User>? loaded = null;
        if (File.Exists(_storePath))
        {
            try
            {
                var json = await File.ReadAllTextAsync(_storePath, ct);
                loaded = JsonSerializer.Deserialize<List<User>>(json, JsonOptions);
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to read users_store.json; re-seeding", ex);
            }
        }

        _users = loaded ?? new List<User>();
        bool changed = loaded == null;

        if (PruneInvalidDummySalespersonAccountsLocked(_users))
            changed = true;

        if (MigrateLegacyDefaultSalesAccountsLocked(_users))
            changed = true;

        foreach (var seed in _seedUsers)
        {
            if (string.IsNullOrWhiteSpace(seed.Username))
                continue;

            if (!_users.Any(u => u.Username.Equals(seed.Username, StringComparison.OrdinalIgnoreCase)))
            {
                var clone = CloneUser(seed);
                if (clone.UpdatedAt > BaselineProvisionedUtc)
                    clone.UpdatedAt = BaselineProvisionedUtc;
                _users.Add(clone);
                changed = true;
            }
        }

        if (_seedSalespeople.Count > 0)
        {
            var addedSalespeople = await ProvisionSalespersonAccountsLockedAsync(_users, _seedSalespeople, ct);
            if (addedSalespeople > 0)
                changed = true;
        }

        if (changed)
            await SaveUsersLockedAsync(_users, ct);

        return _users;
    }

    private static bool PruneInvalidDummySalespersonAccountsLocked(List<User> users)
    {
        // Remove dummy numeric-ID / non-SMN salesperson accounts caused by older workbook parses (e.g. 45645, 45664).
        int removed = users.RemoveAll(u =>
            u.Role == Role.Salesperson &&
            !IdGenerator.IsValidSalespersonId(u.LinkedSalespersonId));

        if (removed > 0)
            Logger.Info($"Removed {removed} invalid non-SMN salesperson account(s) from local store.");

        return removed > 0;
    }

    private static bool MigrateLegacyDefaultSalesAccountsLocked(List<User> users)
    {
        bool changed = false;

        // Migrate legacy "salesperson" seed username to "SMN00001" / password "SMN00001" if untouched.
        var legacySeed = users.FirstOrDefault(u =>
            u.Role == Role.Salesperson &&
            u.Username.Equals("salesperson", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(u.LinkedSalespersonId));

        if (legacySeed != null && VerifySecret(LegacyDefaultSalesPassword, legacySeed.PasswordHash, legacySeed.Salt))
        {
            var targetId = legacySeed.LinkedSalespersonId!.Trim().ToUpperInvariant();
            if (users.Any(u => !ReferenceEquals(u, legacySeed) && u.Username.Equals(targetId, StringComparison.OrdinalIgnoreCase)))
            {
                users.Remove(legacySeed);
            }
            else
            {
                legacySeed.Username = targetId;
                legacySeed.PasswordHash = HashPassword(targetId, out var newSalt);
                legacySeed.Salt = newSalt;
                legacySeed.UpdatedAt = BaselineProvisionedUtc;
            }
            changed = true;
        }

        // Update any auto-provisioned salesperson accounts still using legacy "Sales@123" to their SMN ID password.
        foreach (var u in users)
        {
            if (u.Role == Role.Salesperson &&
                !string.IsNullOrWhiteSpace(u.LinkedSalespersonId) &&
                u.Username.Equals(u.LinkedSalespersonId.Trim(), StringComparison.OrdinalIgnoreCase) &&
                VerifySecret(LegacyDefaultSalesPassword, u.PasswordHash, u.Salt))
            {
                var defaultId = u.LinkedSalespersonId.Trim().ToUpperInvariant();
                u.Username = defaultId;
                u.PasswordHash = HashPassword(defaultId, out var salt);
                u.Salt = salt;
                u.UpdatedAt = BaselineProvisionedUtc;
                changed = true;
            }
        }

        return changed;
    }

    private static async Task<int> ProvisionSalespersonAccountsLockedAsync(
        List<User> users,
        IEnumerable<Salesperson> salespeople,
        CancellationToken ct)
    {
        var missing = new List<Salesperson>();
        var linkedIds = new HashSet<string>(
            users
                .Where(u => !string.IsNullOrWhiteSpace(u.LinkedSalespersonId))
                .Select(u => u.LinkedSalespersonId!.Trim()),
            StringComparer.OrdinalIgnoreCase);

        foreach (var sp in salespeople)
        {
            if (sp == null || sp.IsAdminOnly || !IdGenerator.IsValidSalespersonId(sp.Id))
                continue;

            var spId = IdGenerator.NormalizeSalespersonId(sp.Id);
            if (linkedIds.Add(spId))
                missing.Add(sp);
        }

        if (missing.Count == 0)
            return 0;

        var takenUsernames = new HashSet<string>(
            users.Select(u => u.Username.Trim()),
            StringComparer.OrdinalIgnoreCase);

        var provisioned = await Task.Run(() =>
        {
            var created = new List<User>(missing.Count);
            foreach (var sp in missing)
            {
                ct.ThrowIfCancellationRequested();
                var spId = sp.Id.Trim().ToUpperInvariant();
                var username = spId;
                int suffix = 1;
                while (!takenUsernames.Add(username))
                    username = $"{spId}_{suffix++}";

                // Default username and password both match the Salesperson ID (SMN...).
                var hash = HashPassword(spId, out var salt);
                var answerHash = HashPassword("0001", out var answerSalt);
                created.Add(new User
                {
                    Username = username,
                    Role = Role.Salesperson,
                    PasswordHash = hash,
                    Salt = salt,
                    LinkedSalespersonId = spId,
                    FullName = string.IsNullOrWhiteSpace(sp.DisplayName) ? spId : sp.DisplayName.Trim(),
                    Email = string.Empty,
                    Phone = string.Empty,
                    SecurityQuestion = "Default recovery PIN",
                    SecurityAnswerHash = answerHash,
                    SecurityAnswerSalt = answerSalt,
                    UpdatedAt = BaselineProvisionedUtc
                });
            }
            return created;
        }, ct);

        users.AddRange(provisioned);
        return provisioned.Count;
    }

    private static readonly TimeSpan BackgroundPullCooldown = TimeSpan.FromMinutes(2);

    private async Task TrySyncBeforeReadAsync(bool forcePull, CancellationToken ct)
    {
        if (_cloudHub is not { IsConfigured: true })
            return;

        if (!forcePull)
        {
            if ((DateTime.UtcNow - _lastCloudPullAttemptUtc) < BackgroundPullCooldown)
                return;

            if (Interlocked.CompareExchange(ref _backgroundSyncRunning, 1, 0) != 0)
                return;

            _lastCloudPullAttemptUtc = DateTime.UtcNow;
            _ = Task.Run(async () =>
            {
                try
                {
                    using var quickCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    await SyncUsersInternalAsync(pushLocalChanges: false, quickCts.Token);
                }
                catch (Exception ex)
                {
                    Logger.Warning($"Background account sync skipped (using local accounts): {ex.Message}");
                }
                finally
                {
                    Interlocked.Exchange(ref _backgroundSyncRunning, 0);
                }
            });
            return;
        }

        _lastCloudPullAttemptUtc = DateTime.UtcNow;
        try
        {
            using var quickCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            quickCts.CancelAfter(TimeSpan.FromSeconds(8));
            await SyncUsersInternalAsync(pushLocalChanges: false, quickCts.Token);
        }
        catch (Exception ex)
        {
            Logger.Warning($"Background account sync skipped (using local accounts): {ex.Message}");
        }
    }

    private async Task TrySyncAfterWriteAsync(CancellationToken ct)
    {
        if (_cloudHub is not { IsConfigured: true })
            return;

        try
        {
            await SyncUsersInternalAsync(pushLocalChanges: true, ct);
        }
        catch (Exception ex)
        {
            Logger.Warning($"Cloud user push deferred until next online sync: {ex.Message}");
        }
    }

    private async Task<OperationResult> SyncUsersInternalAsync(bool pushLocalChanges, CancellationToken ct)
    {
        if (_cloudHub is not { IsConfigured: true })
            return OperationResult.Ok("Local account store active (Central Hub not configured).");

        List<User> localSnapshot;
        bool hasPending;
        await _gate.WaitAsync(ct);
        try
        {
            var users = await LoadUsersLockedAsync(ct);
            localSnapshot = users.Select(CloneUser).ToList();
            hasPending = Preferences.Default.Get(Constants.UsersPendingSyncPrefKey, false);
        }
        finally
        {
            _gate.Release();
        }

        CloudUsersSyncResult remoteResult;
        bool pushed;
        if (pushLocalChanges || hasPending)
        {
            remoteResult = await _cloudHub.MergeUsersAsync(localSnapshot, ct);
            pushed = remoteResult.Success;
        }
        else
        {
            remoteResult = await _cloudHub.PullUsersAsync(ct);
            pushed = false;
            if (remoteResult.Success && remoteResult.Users.Count == 0 && localSnapshot.Count > 0)
            {
                remoteResult = await _cloudHub.MergeUsersAsync(localSnapshot, ct);
                pushed = remoteResult.Success;
            }
        }

        if (!remoteResult.Success)
            return OperationResult.Fail(remoteResult.ErrorMessage ?? "Account sync failed.");

        _lastCloudPullUtc = DateTime.UtcNow;
        _lastCloudPullAttemptUtc = DateTime.UtcNow;

        await _gate.WaitAsync(ct);
        try
        {
            var current = await LoadUsersLockedAsync(ct);
            if (MergeUsersByTimestampLocked(current, remoteResult.Users))
                await SaveUsersLockedAsync(current, ct);

            if (pushed)
                Preferences.Default.Set(Constants.UsersPendingSyncPrefKey, false);
        }
        finally
        {
            _gate.Release();
        }

        return OperationResult.Ok("User accounts synchronized with Google Drive Hub.");
    }

    private static bool MergeUsersByTimestampLocked(List<User> localUsers, IEnumerable<User> remoteUsers)
    {
        bool changed = PruneInvalidDummySalespersonAccountsLocked(localUsers);
        foreach (var remote in remoteUsers)
        {
            if (remote == null || string.IsNullOrWhiteSpace(remote.Username))
                continue;

            if (remote.Role == Role.Salesperson && !IdGenerator.IsValidSalespersonId(remote.LinkedSalespersonId))
                continue;

            var existing = localUsers.FirstOrDefault(u => u.Username.Equals(remote.Username.Trim(), StringComparison.OrdinalIgnoreCase));
            if (existing == null)
            {
                localUsers.Add(CloneUser(remote));
                changed = true;
            }
            else if (remote.UpdatedAt > existing.UpdatedAt)
            {
                existing.Role = remote.Role;
                existing.PasswordHash = remote.PasswordHash;
                existing.Salt = remote.Salt;
                existing.LinkedSalespersonId = remote.LinkedSalespersonId;
                existing.FullName = remote.FullName;
                existing.Email = remote.Email;
                existing.Phone = remote.Phone;
                existing.SecurityQuestion = remote.SecurityQuestion;
                existing.SecurityAnswerHash = remote.SecurityAnswerHash;
                existing.SecurityAnswerSalt = remote.SecurityAnswerSalt;
                existing.IsActive = remote.IsActive;
                existing.UpdatedAt = remote.UpdatedAt;
                changed = true;
            }
        }

        return changed;
    }

    private async Task SaveUsersLockedAsync(List<User> users, CancellationToken ct)
    {
        Interlocked.Increment(ref _dataVersion);
        try
        {
            var json = JsonSerializer.Serialize(users, JsonOptions);
            await File.WriteAllTextAsync(_storePath, json, ct);
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to persist users_store.json", ex);
        }
    }

    private static bool VerifySecret(string secret, string storedHash, string storedSalt)
    {
        if (string.IsNullOrWhiteSpace(storedHash) || string.IsNullOrWhiteSpace(storedSalt))
            return false;

        try
        {
            var computedHash = HashPasswordWithSalt(secret, storedSalt);
            return CryptographicOperations.FixedTimeEquals(
                Convert.FromBase64String(computedHash),
                Convert.FromBase64String(storedHash));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string HashPasswordWithSalt(string secret, string salt)
    {
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            secret,
            Convert.FromBase64String(salt),
            100_000,
            HashAlgorithmName.SHA256,
            32);
        return Convert.ToBase64String(hash);
    }

    private static string NormalizePhone(string phone) =>
        new(phone.Where(char.IsDigit).ToArray());

    private static User CloneUser(User u) => new()
    {
        Username = u.Username,
        Role = u.Role,
        PasswordHash = u.PasswordHash,
        Salt = u.Salt,
        LinkedSalespersonId = u.LinkedSalespersonId,
        FullName = u.FullName,
        Email = u.Email,
        Phone = u.Phone,
        SecurityQuestion = u.SecurityQuestion,
        SecurityAnswerHash = u.SecurityAnswerHash,
        SecurityAnswerSalt = u.SecurityAnswerSalt,
        IsActive = u.IsActive,
        UpdatedAt = u.UpdatedAt
    };
}