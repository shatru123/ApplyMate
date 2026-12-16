using System.Text.Json.Serialization;

namespace ApplyMate.Api;

public interface IWorkspaceOwned
{
    Guid WorkspaceId { get; set; }
}

public sealed class Workspace
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "My Workspace";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class UserAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string? ExtensionApiKeyHash { get; set; }
    public DateTime? EmailVerifiedAtUtc { get; set; }
    public string? EmailVerificationTokenHash { get; set; }
    public DateTime? EmailVerificationExpiresAtUtc { get; set; }
    public DateTime? LastVerificationEmailRequestedAtUtc { get; set; }
    public string? PasswordResetTokenHash { get; set; }
    public DateTime? PasswordResetExpiresAtUtc { get; set; }
    public DateTime? LastPasswordResetEmailRequestedAtUtc { get; set; }
    public string? MfaSecretProtected { get; set; }
    public string? MfaPendingSecretProtected { get; set; }
    public DateTime? MfaPendingExpiresAtUtc { get; set; }
    public DateTime? MfaEnabledAtUtc { get; set; }
    public int MfaSessionVersion { get; set; }
    public long? MfaLastAcceptedTotpStep { get; set; }
    public string MfaRecoveryCodeHashesJson { get; set; } = "[]";
    public int MfaFailedAttempts { get; set; }
    public DateTime? MfaLockedUntilUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAtUtc { get; set; }
}

public sealed record RegisterAccountRequest(string FullName, string Email, string Password);
public sealed record LoginAccountRequest(string Email, string Password, string? TotpCode = null, string? RecoveryCode = null);
public sealed record MfaEnrollmentRequest(string CurrentPassword);
public sealed record MfaEnableRequest(string Code);
public sealed record MfaFactorRequest(string CurrentPassword, string Code, string? RecoveryCode = null);
public sealed record MfaEnrollmentResponse(string ManualEntryKey, string AuthenticatorUri, DateTime ExpiresAtUtc);
public sealed record MfaRecoveryCodesResponse(string[] RecoveryCodes);
public sealed class InvalidMfaCodeException(string message) : Exception(message);
public sealed class MfaAuthenticationException(MfaVerificationResult result)
    : Exception("The authenticator code could not be validated.")
{
    public MfaVerificationResult Result { get; } = result;
}
public sealed record CurrentAccountResponse(
    Guid UserId,
    Guid WorkspaceId,
    string Email,
    string FullName,
    DateTime CreatedAtUtc,
    DateTime? EmailVerifiedAtUtc,
    bool MfaEnabled,
    int MfaRecoveryCodesRemaining);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record DeleteAccountRequest(string CurrentPassword, string ConfirmationPhrase);

public sealed record EmailAddressRequest(string Email);
public sealed record VerifyEmailRequest(string Token);
public sealed record ResetPasswordRequest(string Token, string NewPassword);
public sealed record AccountActionToken(UserAccount Account, string Token);
public sealed class InvalidAccountTokenException : Exception;
