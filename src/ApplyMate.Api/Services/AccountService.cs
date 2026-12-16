using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed class AccountService(AppDbContext db, WorkspaceContext workspaceContext, MfaSecretProtector mfaSecretProtector)
{
    private const int Iterations = 210_000;
    private static readonly TimeSpan EmailActionCooldown = TimeSpan.FromMinutes(2);
    private static readonly Regex EmailPattern = new(
        @"^[^\s@]+@[^\s@]+\.[^\s@]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public async Task<(UserAccount Account, CandidateProfile Profile, string VerificationToken)> RegisterAsync(
        RegisterAccountRequest request,
        CancellationToken ct)
    {
        if (request is null) throw new ArgumentException("Registration details are required.");
        var email = (request.Email ?? "").Trim();
        var normalizedEmail = email.ToUpperInvariant();
        if (email.Length > 254 || !EmailPattern.IsMatch(email))
            throw new ArgumentException("Enter a valid email address.");
        if (string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length > 200)
            throw new ArgumentException("Full name is required and must be 200 characters or fewer.");
        if (request.Password is null || request.Password.Length < 12 || request.Password.Length > 256)
            throw new ArgumentException("Password must contain between 12 and 256 characters.");

        if (await db.UserAccounts.AnyAsync(x => x.NormalizedEmail == normalizedEmail, ct))
            throw new DuplicateAccountException("An account with this email address already exists.");

        var workspace = new Workspace
        {
            Id = Guid.NewGuid(),
            Name = $"{request.FullName.Trim()}'s Workspace",
            CreatedAtUtc = DateTime.UtcNow
        };
        var verificationToken = CreateOpaqueToken();
        var now = DateTime.UtcNow;
        var account = new UserAccount
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspace.Id,
            Email = email,
            NormalizedEmail = normalizedEmail,
            PasswordHash = HashPassword(request.Password),
            EmailVerificationTokenHash = HashToken(verificationToken),
            EmailVerificationExpiresAtUtc = now.AddHours(24),
            LastVerificationEmailRequestedAtUtc = now,
            CreatedAtUtc = now
        };

        workspaceContext.UseWorkspace(workspace.Id);
        var profile = new CandidateProfile
        {
            Id = 1,
            WorkspaceId = workspace.Id,
            FullName = ValidationHelpers.SanitizeBounded(request.FullName, 200),
            Email = email,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.Workspaces.Add(workspace);
        db.UserAccounts.Add(account);
        db.CandidateProfiles.Add(profile);
        db.WorkspaceSettings.Add(new WorkspaceSettings
        {
            Id = 1,
            WorkspaceId = workspace.Id,
            AllowedStageTransitionsJson = System.Text.Json.JsonSerializer.Serialize(ApplicationStages.DefaultTransitions),
            UpdatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
        return (account, profile, verificationToken);
    }

    public async Task<UserAccount?> AuthenticateAsync(LoginAccountRequest request, CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
            return null;

        var normalizedEmail = request.Email.Trim().ToUpperInvariant();
        var account = await db.UserAccounts.FirstOrDefaultAsync(x => x.NormalizedEmail == normalizedEmail, ct);
        if (account is null || !VerifyPassword(request.Password, account.PasswordHash))
            return null;

        return account;
    }

    public async Task<CurrentAccountResponse?> GetCurrentAsync(Guid userId, CancellationToken ct)
    {
        var account = await db.UserAccounts.FirstOrDefaultAsync(x => x.Id == userId, ct);
        if (account is null) return null;
        workspaceContext.UseWorkspace(account.WorkspaceId);
        var profile = await db.CandidateProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct);
        var recoveryHashes = System.Text.Json.JsonSerializer.Deserialize<List<string>>(account.MfaRecoveryCodeHashesJson) ?? [];
        return new CurrentAccountResponse(
            account.Id,
            account.WorkspaceId,
            account.Email,
            profile?.FullName ?? "",
            account.CreatedAtUtc,
            account.EmailVerifiedAtUtc,
            account.MfaEnabledAtUtc is not null,
            recoveryHashes.Count);
    }


    public async Task<AccountActionToken?> CreateEmailVerificationTokenAsync(string email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var normalizedEmail = email.Trim().ToUpperInvariant();
        var account = await db.UserAccounts.FirstOrDefaultAsync(
            x => x.NormalizedEmail == normalizedEmail && x.EmailVerifiedAtUtc == null, ct);
        if (account is null) return null;

        var now = DateTime.UtcNow;
        if (account.LastVerificationEmailRequestedAtUtc is { } lastRequestedAt &&
            lastRequestedAt > now - EmailActionCooldown)
            return null;

        var token = CreateOpaqueToken();
        account.EmailVerificationTokenHash = HashToken(token);
        account.EmailVerificationExpiresAtUtc = now.AddHours(24);
        account.LastVerificationEmailRequestedAtUtc = now;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request already rotated the token or claimed the verification-email cooldown.
            return null;
        }

        return new AccountActionToken(account, token);
    }

    public async Task<UserAccount> VerifyEmailAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidAccountTokenException();

        var tokenHash = HashToken(token);
        var now = DateTime.UtcNow;
        var account = await db.UserAccounts.FirstOrDefaultAsync(
            x => x.EmailVerificationTokenHash == tokenHash &&
                 x.EmailVerificationExpiresAtUtc > now &&
                 x.EmailVerifiedAtUtc == null, ct);

        if (account is null) throw new InvalidAccountTokenException();

        account.EmailVerifiedAtUtc = now;
        account.EmailVerificationTokenHash = null;
        account.EmailVerificationExpiresAtUtc = null;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new InvalidAccountTokenException();
        }

        return account;
    }

    public async Task<AccountActionToken?> CreatePasswordResetTokenAsync(string email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var normalizedEmail = email.Trim().ToUpperInvariant();
        var account = await db.UserAccounts.FirstOrDefaultAsync(
            x => x.NormalizedEmail == normalizedEmail && x.EmailVerifiedAtUtc != null, ct);
        if (account is null) return null;

        var now = DateTime.UtcNow;
        if (account.LastPasswordResetEmailRequestedAtUtc is { } lastRequestedAt &&
            lastRequestedAt > now - EmailActionCooldown)
            return null;

        var token = CreateOpaqueToken();
        account.PasswordResetTokenHash = HashToken(token);
        account.PasswordResetExpiresAtUtc = now.AddHours(1);
        account.LastPasswordResetEmailRequestedAtUtc = now;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Keep the public response unchanged when concurrent requests race.
            return null;
        }

        return new AccountActionToken(account, token);
    }

    public async Task ResetPasswordAsync(string token, string newPassword, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidAccountTokenException();
        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 12 || newPassword.Length > 256)
            throw new ArgumentException("New password must contain between 12 and 256 characters.");

        var tokenHash = HashToken(token);
        var now = DateTime.UtcNow;
        var account = await db.UserAccounts.FirstOrDefaultAsync(
            x => x.PasswordResetTokenHash == tokenHash &&
                 x.PasswordResetExpiresAtUtc > now &&
                 x.EmailVerifiedAtUtc != null, ct);

        if (account is null) throw new InvalidAccountTokenException();
        if (VerifyPassword(newPassword, account.PasswordHash))
            throw new ArgumentException("Choose a password that is different from your current password.");

        account.PasswordHash = HashPassword(newPassword);
        account.PasswordResetTokenHash = null;
        account.PasswordResetExpiresAtUtc = null;
        account.ExtensionApiKeyHash = null;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new InvalidAccountTokenException();
        }
    }

    public async Task<MfaEnrollmentResponse> BeginMfaEnrollmentAsync(
        Guid userId,
        string currentPassword,
        CancellationToken ct)
    {
        if (!mfaSecretProtector.IsConfigured) throw new MfaNotConfiguredException();
        if (string.IsNullOrEmpty(currentPassword)) throw new ArgumentException("Enter your current password.");

        var account = await db.UserAccounts.FirstOrDefaultAsync(x => x.Id == userId, ct)
            ?? throw new KeyNotFoundException("Account not found.");
        if (!VerifyPassword(currentPassword, account.PasswordHash))
            throw new InvalidCurrentPasswordException();
        if (account.MfaEnabledAtUtc is not null)
            throw new InvalidOperationException("Authenticator MFA is already enabled. Disable it before starting a new enrollment.");

        var secret = TotpAuthenticator.GenerateSecret();
        var now = DateTime.UtcNow;
        account.MfaPendingSecretProtected = mfaSecretProtector.Protect(secret, account.Id);
        account.MfaPendingExpiresAtUtc = now.AddMinutes(10);
        await db.SaveChangesAsync(ct);

        return new MfaEnrollmentResponse(
            secret,
            TotpAuthenticator.BuildProvisioningUri("ApplyMate", account.Email, secret),
            account.MfaPendingExpiresAtUtc.Value);
    }

    public async Task<MfaRecoveryCodesResponse> ConfirmMfaEnrollmentAsync(
        Guid userId,
        string code,
        CancellationToken ct)
    {
        var account = await db.UserAccounts.FirstOrDefaultAsync(x => x.Id == userId, ct)
            ?? throw new KeyNotFoundException("Account not found.");
        if (account.MfaEnabledAtUtc is not null)
            throw new InvalidOperationException("Authenticator MFA is already enabled.");
        if (string.IsNullOrWhiteSpace(account.MfaPendingSecretProtected) ||
            account.MfaPendingExpiresAtUtc is null ||
            account.MfaPendingExpiresAtUtc <= DateTime.UtcNow)
            throw new InvalidMfaCodeException("Authenticator setup expired. Start enrollment again.");

        string secret;
        try
        {
            secret = mfaSecretProtector.Unprotect(account.MfaPendingSecretProtected, account.Id);
        }
        catch (Exception ex) when (ex is MfaNotConfiguredException or CryptographicException)
        {
            throw new MfaSecretUnavailableException();
        }

        if (!TotpAuthenticator.TryValidateCode(secret, code, DateTimeOffset.UtcNow, null, out var acceptedStep))
            throw new InvalidMfaCodeException("The authenticator code is invalid. Check your device clock and try again.");

        var recoveryCodes = GenerateRecoveryCodes();
        account.MfaSecretProtected = account.MfaPendingSecretProtected;
        account.MfaPendingSecretProtected = null;
        account.MfaPendingExpiresAtUtc = null;
        account.MfaEnabledAtUtc = DateTime.UtcNow;
        account.MfaSessionVersion = checked(account.MfaSessionVersion + 1);
        account.MfaLastAcceptedTotpStep = acceptedStep;
        account.MfaRecoveryCodeHashesJson = System.Text.Json.JsonSerializer.Serialize(
            recoveryCodes.Select(HashRecoveryCode).ToArray());
        account.MfaFailedAttempts = 0;
        account.MfaLockedUntilUtc = null;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new InvalidMfaCodeException("Authenticator setup changed. Start enrollment again.");
        }

        return new MfaRecoveryCodesResponse(recoveryCodes);
    }

    public async Task RecordSuccessfulLoginAsync(Guid userId, CancellationToken ct)
    {
        var account = await db.UserAccounts.FirstOrDefaultAsync(x => x.Id == userId, ct)
            ?? throw new KeyNotFoundException("Account not found.");
        account.LastLoginAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task<MfaVerificationResult> VerifyMfaForLoginAsync(
        Guid userId,
        string? totpCode,
        string? recoveryCode,
        CancellationToken ct)
    {
        var account = await db.UserAccounts.FirstOrDefaultAsync(x => x.Id == userId, ct);
        if (account?.MfaEnabledAtUtc is null) return MfaVerificationResult.NotEnabled;

        var result = await VerifyMfaFactorAsync(account, totpCode, recoveryCode, ct);
        if (result == MfaVerificationResult.Valid)
        {
            account.LastLoginAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        return result;
    }

    public async Task DisableMfaAsync(
        Guid userId,
        MfaFactorRequest request,
        CancellationToken ct)
    {
        if (request is null || string.IsNullOrEmpty(request.CurrentPassword))
            throw new ArgumentException("Enter your current password.");
        var account = await db.UserAccounts.FirstOrDefaultAsync(x => x.Id == userId, ct)
            ?? throw new KeyNotFoundException("Account not found.");
        if (!VerifyPassword(request.CurrentPassword, account.PasswordHash))
            throw new InvalidCurrentPasswordException();

        var (totpCode, recoveryCode) = SplitMfaFactor(request.Code, request.RecoveryCode);
        var result = await VerifyMfaFactorAsync(account, totpCode, recoveryCode, ct);
        if (result != MfaVerificationResult.Valid)
            throw new MfaAuthenticationException(result);

        account.MfaSecretProtected = null;
        account.MfaPendingSecretProtected = null;
        account.MfaPendingExpiresAtUtc = null;
        account.MfaEnabledAtUtc = null;
        account.MfaSessionVersion = checked(account.MfaSessionVersion + 1);
        account.MfaLastAcceptedTotpStep = null;
        account.MfaRecoveryCodeHashesJson = "[]";
        account.MfaFailedAttempts = 0;
        account.MfaLockedUntilUtc = null;
        await db.SaveChangesAsync(ct);
    }

    public async Task<MfaRecoveryCodesResponse> RegenerateMfaRecoveryCodesAsync(
        Guid userId,
        MfaFactorRequest request,
        CancellationToken ct)
    {
        if (request is null || string.IsNullOrEmpty(request.CurrentPassword))
            throw new ArgumentException("Enter your current password.");
        var account = await db.UserAccounts.FirstOrDefaultAsync(x => x.Id == userId, ct)
            ?? throw new KeyNotFoundException("Account not found.");
        if (!VerifyPassword(request.CurrentPassword, account.PasswordHash))
            throw new InvalidCurrentPasswordException();

        var (totpCode, recoveryCode) = SplitMfaFactor(request.Code, request.RecoveryCode);
        var result = await VerifyMfaFactorAsync(account, totpCode, recoveryCode, ct);
        if (result != MfaVerificationResult.Valid)
            throw new MfaAuthenticationException(result);

        var recoveryCodes = GenerateRecoveryCodes();
        account.MfaRecoveryCodeHashesJson = System.Text.Json.JsonSerializer.Serialize(
            recoveryCodes.Select(HashRecoveryCode).ToArray());
        await db.SaveChangesAsync(ct);
        return new MfaRecoveryCodesResponse(recoveryCodes);
    }

    private static (string? TotpCode, string? RecoveryCode) SplitMfaFactor(string code, string? recoveryCode)
    {
        if (!string.IsNullOrWhiteSpace(recoveryCode))
            return (null, recoveryCode);
        var normalized = (code ?? "").Trim();
        return normalized.Length == TotpAuthenticator.Digits && normalized.All(char.IsAsciiDigit)
            ? (normalized, null)
            : (null, normalized);
    }

    private async Task<MfaVerificationResult> VerifyMfaFactorAsync(
        UserAccount account,
        string? totpCode,
        string? recoveryCode,
        CancellationToken ct)
    {
        if (account.MfaEnabledAtUtc is null || string.IsNullOrWhiteSpace(account.MfaSecretProtected))
            return MfaVerificationResult.NotEnabled;

        var now = DateTime.UtcNow;
        if (account.MfaLockedUntilUtc is { } lockedUntil && lockedUntil > now)
            return MfaVerificationResult.Locked;

        var hasTotp = !string.IsNullOrWhiteSpace(totpCode);
        var hasRecovery = !string.IsNullOrWhiteSpace(recoveryCode);
        if (!hasTotp && !hasRecovery) return MfaVerificationResult.Required;
        if (hasTotp && hasRecovery) return await RecordMfaFailureAsync(account, ct);

        var accepted = false;
        if (hasTotp)
        {
            string secret;
            try
            {
                secret = mfaSecretProtector.Unprotect(account.MfaSecretProtected, account.Id);
            }
            catch (Exception ex) when (ex is MfaNotConfiguredException or CryptographicException)
            {
                throw new MfaSecretUnavailableException();
            }

            if (TotpAuthenticator.TryValidateCode(
                secret, totpCode, DateTimeOffset.UtcNow, account.MfaLastAcceptedTotpStep, out var step))
            {
                account.MfaLastAcceptedTotpStep = step;
                accepted = true;
            }
        }
        else if (hasRecovery)
        {
            var hashes = System.Text.Json.JsonSerializer.Deserialize<List<string>>(account.MfaRecoveryCodeHashesJson) ?? [];
            var suppliedHash = Convert.FromHexString(HashRecoveryCode(recoveryCode!));
            var matchingIndex = -1;
            for (var i = 0; i < hashes.Count; i++)
            {
                byte[] storedHash;
                try { storedHash = Convert.FromHexString(hashes[i]); }
                catch (FormatException) { continue; }

                if (storedHash.Length == suppliedHash.Length &&
                    CryptographicOperations.FixedTimeEquals(storedHash, suppliedHash))
                    matchingIndex = i;
            }

            if (matchingIndex >= 0)
            {
                hashes.RemoveAt(matchingIndex);
                account.MfaRecoveryCodeHashesJson = System.Text.Json.JsonSerializer.Serialize(hashes);
                accepted = true;
            }
        }

        if (!accepted)
            return await RecordMfaFailureAsync(account, ct);

        account.MfaFailedAttempts = 0;
        account.MfaLockedUntilUtc = null;
        try
        {
            await db.SaveChangesAsync(ct);
            return MfaVerificationResult.Valid;
        }
        catch (DbUpdateConcurrencyException)
        {
            return MfaVerificationResult.Invalid;
        }
    }

    private async Task<MfaVerificationResult> RecordMfaFailureAsync(UserAccount account, CancellationToken ct)
    {
        account.MfaFailedAttempts = Math.Min(account.MfaFailedAttempts + 1, 5);
        if (account.MfaFailedAttempts >= 5)
            account.MfaLockedUntilUtc = DateTime.UtcNow.AddMinutes(10);

        try
        {
            await db.SaveChangesAsync(ct);
            return MfaVerificationResult.Invalid;
        }
        catch (DbUpdateConcurrencyException)
        {
            return MfaVerificationResult.Locked;
        }
    }

    private static string[] GenerateRecoveryCodes() =>
        Enumerable.Range(0, 10)
            .Select(_ => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)))
            .Select(code => string.Join("-", Enumerable.Range(0, 4).Select(i => code.Substring(i * 8, 8))))
            .ToArray();

    private static string HashRecoveryCode(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            TotpAuthenticator.NormalizeRecoveryCode(code)))).ToLowerInvariant();

    private static string CreateOpaqueToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    public async Task<UserAccount> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        CancellationToken ct)
    {
        if (request is null || string.IsNullOrEmpty(request.CurrentPassword))
            throw new ArgumentException("Enter your current password.");
        if (string.IsNullOrEmpty(request.NewPassword) ||
            request.NewPassword.Length < 12 ||
            request.NewPassword.Length > 256)
            throw new ArgumentException("New password must contain between 12 and 256 characters.");

        var account = await db.UserAccounts.FirstOrDefaultAsync(x => x.Id == userId, ct)
            ?? throw new KeyNotFoundException("Account not found.");

        if (!VerifyPassword(request.CurrentPassword, account.PasswordHash))
            throw new InvalidCurrentPasswordException();

        if (VerifyPassword(request.NewPassword, account.PasswordHash))
            throw new ArgumentException("Choose a new password that is different from your current password.");

        account.PasswordHash = HashPassword(request.NewPassword);
        // A password change invalidates every previously issued browser session and extension key.
        account.ExtensionApiKeyHash = null;
        await db.SaveChangesAsync(ct);
        return account;
    }

    public async Task<int> DeleteAccountAsync(
        Guid userId,
        DeleteAccountRequest request,
        DataManagementService dataManagement,
        CancellationToken ct)
    {
        if (request is null || string.IsNullOrEmpty(request.CurrentPassword))
            throw new ArgumentException("Enter your current password to confirm account deletion.");
        if (!string.Equals(request.ConfirmationPhrase, "DELETE MY ACCOUNT", StringComparison.Ordinal))
            throw new ArgumentException("Type DELETE MY ACCOUNT exactly to permanently delete your account.");

        var account = await db.UserAccounts.FirstOrDefaultAsync(x => x.Id == userId, ct)
            ?? throw new KeyNotFoundException("Account not found.");

        if (!VerifyPassword(request.CurrentPassword, account.PasswordHash))
            throw new InvalidCurrentPasswordException();

        var workspaceId = account.WorkspaceId;
        workspaceContext.UseWorkspace(workspaceId);

        async Task<int> ExecuteDeleteAsync()
        {
            var deletedFiles = await dataManagement.PurgeCurrentWorkspaceInternalAsync(
                resumeStorageRoot: null,
                reseedDefaults: false,
                ct);

            var trackedAccount = await db.UserAccounts.FirstOrDefaultAsync(x => x.Id == userId, ct);
            if (trackedAccount is not null)
                db.UserAccounts.Remove(trackedAccount);

            var hasRemainingUsers = await db.UserAccounts
                .AnyAsync(x => x.WorkspaceId == workspaceId && x.Id != userId, ct);
            if (!hasRemainingUsers)
            {
                var workspace = await db.Workspaces.FirstOrDefaultAsync(x => x.Id == workspaceId, ct);
                if (workspace is not null)
                    db.Workspaces.Remove(workspace);
            }

            await db.SaveChangesAsync(ct);
            return deletedFiles;
        }

        if (!db.Database.IsRelational())
            return await ExecuteDeleteAsync();

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var files = await ExecuteDeleteAsync();
            await transaction.CommitAsync(ct);
            return files;
        });
    }

    public static string GetAuthVersion(string passwordHash) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash ?? ""))).ToLowerInvariant();

    public static string GetAuthVersion(UserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        // Preserve existing sessions for candidates who have never changed MFA state.
        // Each enable/disable transition increments the version so old sessions never revive.
        if (account.MfaSessionVersion == 0)
            return GetAuthVersion(account.PasswordHash);

        var securityState = $"{account.PasswordHash}|mfa-session:{account.MfaSessionVersion}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(securityState))).ToLowerInvariant();
    }

    public Task<UserAccount?> GetAccountForAuthenticationAsync(Guid userId, CancellationToken ct) =>
        db.UserAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId, ct);

    public async Task<string> GenerateExtensionApiKeyAsync(Guid userId, CancellationToken ct)
    {
        var account = await db.UserAccounts.FirstOrDefaultAsync(x => x.Id == userId, ct)
            ?? throw new KeyNotFoundException("Account not found.");
        var rawKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        account.ExtensionApiKeyHash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(rawKey))).ToLowerInvariant();
        await db.SaveChangesAsync(ct);
        return rawKey;
    }

    public static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool VerifyPassword(string password, string encoded)
    {
        var parts = (encoded ?? "").Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" ||
            !int.TryParse(parts[1], out var iterations) ||
            iterations < 100_000 || iterations > 1_000_000)
            return false;

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            if (salt.Length != 16 || expected.Length != 32) return false;
            var actual = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

public sealed class DuplicateAccountException(string message) : Exception(message);

public sealed class InvalidCurrentPasswordException : Exception;
