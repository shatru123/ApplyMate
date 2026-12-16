using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace ApplyMate.Api;

/// <summary>Encrypts authenticator secrets with a deployment-managed 256-bit AES-GCM key.</summary>
public sealed class MfaSecretProtector(IConfiguration configuration)
{
    private const byte FormatVersion = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private byte[]? GetKey()
    {
        var encoded = configuration["Mfa:EncryptionKeyBase64"]?.Trim();
        if (string.IsNullOrWhiteSpace(encoded)) return null;

        try
        {
            var key = Convert.FromBase64String(encoded);
            return key.Length == 32 ? key : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public bool IsConfigured => GetKey() is not null;

    public string Protect(string plaintext, Guid accountId)
    {
        var key = GetKey() ?? throw new MfaNotConfiguredException();
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagSize];

        var associatedData = Encoding.ASCII.GetBytes(accountId.ToString("N"));
        using (var aes = new AesGcm(key, TagSize))
            aes.Encrypt(nonce, plaintextBytes, ciphertext, tag, associatedData);

        var envelope = new byte[1 + NonceSize + TagSize + ciphertext.Length];
        envelope[0] = FormatVersion;
        nonce.CopyTo(envelope, 1);
        tag.CopyTo(envelope, 1 + NonceSize);
        ciphertext.CopyTo(envelope, 1 + NonceSize + TagSize);
        CryptographicOperations.ZeroMemory(plaintextBytes);
        return Convert.ToBase64String(envelope);
    }

    public string Unprotect(string protectedValue, Guid accountId)
    {
        var key = GetKey() ?? throw new MfaNotConfiguredException();
        byte[] envelope;
        try
        {
            envelope = Convert.FromBase64String(protectedValue);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("The stored authenticator secret is invalid.", ex);
        }

        if (envelope.Length < 1 + NonceSize + TagSize || envelope[0] != FormatVersion)
            throw new CryptographicException("The stored authenticator secret has an unsupported format.");

        var nonce = envelope.AsSpan(1, NonceSize);
        var tag = envelope.AsSpan(1 + NonceSize, TagSize);
        var ciphertext = envelope.AsSpan(1 + NonceSize + TagSize);
        var plaintext = new byte[ciphertext.Length];

        var associatedData = Encoding.ASCII.GetBytes(accountId.ToString("N"));
        using (var aes = new AesGcm(key, TagSize))
            aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);

        try
        {
            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}

public static class TotpAuthenticator
{
    public const int Digits = 6;
    public const int PeriodSeconds = 30;
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string GenerateSecret() =>
        EncodeBase32(RandomNumberGenerator.GetBytes(20));

    public static string GenerateCode(string base32Secret, long timeStep)
    {
        if (timeStep < 0) throw new ArgumentOutOfRangeException(nameof(timeStep));
        var key = DecodeBase32(base32Secret);
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, timeStep);
        var digest = HMACSHA1.HashData(key, counter);
        var offset = digest[^1] & 0x0f;
        var binary = ((digest[offset] & 0x7f) << 24) |
                     ((digest[offset + 1] & 0xff) << 16) |
                     ((digest[offset + 2] & 0xff) << 8) |
                     (digest[offset + 3] & 0xff);
        var otp = binary % 1_000_000;
        CryptographicOperations.ZeroMemory(key);
        CryptographicOperations.ZeroMemory(digest);
        return otp.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    public static bool TryValidateCode(
        string base32Secret,
        string? suppliedCode,
        DateTimeOffset now,
        long? lastAcceptedStep,
        out long acceptedStep)
    {
        acceptedStep = -1;
        var code = (suppliedCode ?? "").Trim();
        if (code.Length != Digits || code.Any(c => c is < '0' or > '9'))
            return false;

        var currentStep = now.ToUnixTimeSeconds() / PeriodSeconds;
        foreach (var step in new[] { currentStep, currentStep - 1, currentStep + 1 })
        {
            if (step < 0 || (lastAcceptedStep.HasValue && step <= lastAcceptedStep.Value))
                continue;

            var expected = GenerateCode(base32Secret, step);
            if (CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(expected),
                Encoding.ASCII.GetBytes(code)))
            {
                acceptedStep = step;
                return true;
            }
        }

        return false;
    }

    public static string BuildProvisioningUri(string issuer, string accountName, string secret)
    {
        var label = Uri.EscapeDataString($"{issuer}:{accountName}");
        return $"otpauth://totp/{label}?secret={Uri.EscapeDataString(secret)}" +
               $"&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={PeriodSeconds}";
    }

    public static string NormalizeRecoveryCode(string code) =>
        (code ?? "").Replace("-", "", StringComparison.Ordinal).Trim().ToUpperInvariant();

    private static string EncodeBase32(ReadOnlySpan<byte> data)
    {
        var output = new StringBuilder((data.Length * 8 + 4) / 5);
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var value in data)
        {
            buffer = (buffer << 8) | value;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                output.Append(Base32Alphabet[(buffer >> (bitsLeft - 5)) & 31]);
                bitsLeft -= 5;
            }
        }

        if (bitsLeft > 0)
            output.Append(Base32Alphabet[(buffer << (5 - bitsLeft)) & 31]);
        return output.ToString();
    }

    private static byte[] DecodeBase32(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new FormatException("Authenticator secret is empty.");

        var normalized = value.Trim().TrimEnd('=').ToUpperInvariant();
        var output = new List<byte>(normalized.Length * 5 / 8);
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var character in normalized)
        {
            var index = Base32Alphabet.IndexOf(character);
            if (index < 0) throw new FormatException("Authenticator secret contains invalid Base32 characters.");

            buffer = (buffer << 5) | index;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                output.Add((byte)((buffer >> (bitsLeft - 8)) & 0xff));
                bitsLeft -= 8;
            }
        }

        return output.ToArray();
    }
}

public sealed class MfaNotConfiguredException
    : Exception("Authenticator MFA is unavailable because the server encryption key is not configured.");

public enum MfaVerificationResult
{
    Valid,
    Required,
    Invalid,
    Locked,
    NotEnabled
}

public sealed record MfaEnrollmentRequest(string CurrentPassword);
public sealed record MfaEnableRequest(string Code);
public sealed record MfaFactorRequest(string CurrentPassword, string Code, string? RecoveryCode = null);
public sealed record MfaEnrollmentResponse(string ManualEntryKey, string AuthenticatorUri, DateTime ExpiresAtUtc);
public sealed record MfaRecoveryCodesResponse(string[] RecoveryCodes);

public sealed class MfaSecretUnavailableException
    : Exception("The authenticator secret could not be decrypted. Restore the configured MFA encryption key.");
