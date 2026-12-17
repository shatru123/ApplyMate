using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ApplyMate.Api.Tests;

public sealed class MfaAuthenticationTests
{
    [Fact]
    public void Totp_matches_the_RFC_6238_SHA1_six_digit_vector()
    {
        const string rfcSecret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

        Assert.Equal("287082", TotpAuthenticator.GenerateCode(rfcSecret, 1));
        Assert.True(TotpAuthenticator.TryValidateCode(
            rfcSecret, "287082", DateTimeOffset.FromUnixTimeSeconds(59), null, out var acceptedStep));
        Assert.Equal(1, acceptedStep);
    }

    [Fact]
    public void Encrypted_authenticator_secrets_are_bound_to_the_candidate_account()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mfa:EncryptionKeyBase64"] = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="
            })
            .Build();
        var protector = new MfaSecretProtector(configuration);
        var accountId = Guid.NewGuid();
        var otherAccountId = Guid.NewGuid();
        const string secret = "JBSWY3DPEHPK3PXP";

        var encrypted = protector.Protect(secret, accountId);

        Assert.Equal(secret, protector.Unprotect(encrypted, accountId));
        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(encrypted, otherAccountId));
    }

    [Fact]
    public void Totp_code_cannot_be_accepted_twice_for_the_same_time_step()
    {
        const string secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        const long step = 10;
        var code = TotpAuthenticator.GenerateCode(secret, step);

        Assert.False(TotpAuthenticator.TryValidateCode(
            secret, code, DateTimeOffset.FromUnixTimeSeconds(step * 30), step, out _));
    }

    [Fact]
    public async Task Enrollment_encrypts_secret_and_login_requires_TOTP_or_one_use_recovery_code()
    {
        using var factory = NewFactory();
        using var candidate = NewCookieClient(factory);
        const string email = "mfa-candidate@example.com";
        const string password = "Mfa-Candidate-Password-2026!";

        await RegisterAndVerifyAsync(factory, candidate, email, password);

        using var olderBrowser = NewCookieClient(factory);
        var olderBrowserLogin = await olderBrowser.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginAccountRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, olderBrowserLogin.StatusCode);

        var enrollment = await candidate.PostAsJsonAsync(
            "/api/v1/auth/mfa/enroll",
            new MfaEnrollmentRequest(password));
        Assert.Equal(HttpStatusCode.OK, enrollment.StatusCode);
        var enrollmentPayload = await enrollment.Content.ReadFromJsonAsync<MfaEnrollmentResponse>();
        Assert.NotNull(enrollmentPayload);
        Assert.False(string.IsNullOrWhiteSpace(enrollmentPayload.ManualEntryKey));
        var provisioningUri = new Uri(enrollmentPayload.AuthenticatorUri);
        var decodedLabel = Uri.UnescapeDataString(provisioningUri.AbsolutePath.TrimStart('/'));
        Assert.StartsWith("ApplyMate:", decodedLabel);

        var currentStep = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / TotpAuthenticator.PeriodSeconds;
        var enrollmentCode = TotpAuthenticator.GenerateCode(enrollmentPayload.ManualEntryKey, currentStep);
        var enable = await candidate.PostAsJsonAsync(
            "/api/v1/auth/mfa/enable",
            new MfaEnableRequest(enrollmentCode));
        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        var enabledPayload = await enable.Content.ReadFromJsonAsync<MfaRecoveryCodesResponse>();
        Assert.NotNull(enabledPayload);
        Assert.Equal(10, enabledPayload.RecoveryCodes.Length);

        var currentSessionProfile = await candidate.GetAsync("/api/v1/candidate/profile");
        Assert.Equal(HttpStatusCode.OK, currentSessionProfile.StatusCode);
        var previousSessionProfile = await olderBrowser.GetAsync("/api/v1/candidate/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, previousSessionProfile.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var account = await db.UserAccounts.SingleAsync(x => x.NormalizedEmail == email.ToUpperInvariant());
            Assert.NotNull(account.MfaSecretProtected);
            Assert.NotEqual(enrollmentPayload.ManualEntryKey, account.MfaSecretProtected);
            Assert.NotNull(account.MfaEnabledAtUtc);
            Assert.Equal(10, JsonSerializer.Deserialize<string[]>(account.MfaRecoveryCodeHashesJson)?.Length);
        }

        await candidate.PostAsync("/api/v1/auth/logout", null);
        using var anonymous = factory.CreateClient();

        var passwordOnly = await anonymous.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginAccountRequest(email, password));
        Assert.Equal(HttpStatusCode.Unauthorized, passwordOnly.StatusCode);
        var challenge = await passwordOnly.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("MFA_REQUIRED", challenge.GetProperty("code").GetString());

        var nextStepCode = TotpAuthenticator.GenerateCode(enrollmentPayload.ManualEntryKey, currentStep + 1);
        var validTotpLogin = await anonymous.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginAccountRequest(email, password, TotpCode: nextStepCode));
        Assert.Equal(HttpStatusCode.OK, validTotpLogin.StatusCode);

        await anonymous.PostAsync("/api/v1/auth/logout", null);
        var replayedCode = await anonymous.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginAccountRequest(email, password, TotpCode: nextStepCode));
        Assert.Equal(HttpStatusCode.Unauthorized, replayedCode.StatusCode);
        var replayError = await replayedCode.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("MFA_INVALID", replayError.GetProperty("code").GetString());

        var recoveryLogin = await anonymous.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginAccountRequest(email, password, RecoveryCode: enabledPayload.RecoveryCodes[0]));
        Assert.Equal(HttpStatusCode.OK, recoveryLogin.StatusCode);

        await anonymous.PostAsync("/api/v1/auth/logout", null);
        var reusedRecoveryCode = await anonymous.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginAccountRequest(email, password, RecoveryCode: enabledPayload.RecoveryCodes[0]));
        Assert.Equal(HttpStatusCode.Unauthorized, reusedRecoveryCode.StatusCode);
        var recoveryError = await reusedRecoveryCode.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("MFA_INVALID", recoveryError.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Disabling_MFA_with_a_recovery_code_revokes_other_sessions_and_allows_password_login()
    {
        using var factory = NewFactory();
        using var candidate = NewCookieClient(factory);
        const string email = "mfa-disable@example.com";
        const string password = "Mfa-Disable-Password-2026!";
        await RegisterAndVerifyAsync(factory, candidate, email, password);

        using var olderBrowser = NewCookieClient(factory);
        var priorLogin = await olderBrowser.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginAccountRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, priorLogin.StatusCode);

        var enrollment = await candidate.PostAsJsonAsync(
            "/api/v1/auth/mfa/enroll", new MfaEnrollmentRequest(password));
        var enrollmentPayload = await enrollment.Content.ReadFromJsonAsync<MfaEnrollmentResponse>();
        Assert.NotNull(enrollmentPayload);
        var step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / TotpAuthenticator.PeriodSeconds;
        var enabled = await candidate.PostAsJsonAsync(
            "/api/v1/auth/mfa/enable",
            new MfaEnableRequest(TotpAuthenticator.GenerateCode(enrollmentPayload.ManualEntryKey, step)));
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        var recovery = await enabled.Content.ReadFromJsonAsync<MfaRecoveryCodesResponse>();
        Assert.NotNull(recovery);

        var disable = await candidate.PostAsJsonAsync(
            "/api/v1/auth/mfa/disable",
            new MfaFactorRequest(password, recovery.RecoveryCodes[0]));
        Assert.Equal(HttpStatusCode.NoContent, disable.StatusCode);

        using var anonymous = factory.CreateClient();
        var currentSessionProfile = await candidate.GetAsync("/api/v1/candidate/profile");
        Assert.Equal(HttpStatusCode.OK, currentSessionProfile.StatusCode);
        var previousSessionProfile = await olderBrowser.GetAsync("/api/v1/candidate/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, previousSessionProfile.StatusCode);

        var passwordOnly = await anonymous.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginAccountRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, passwordOnly.StatusCode);
    }

    [Fact]
    public async Task Five_invalid_second_factor_attempts_lock_MFA_login_for_ten_minutes()
    {
        using var factory = NewFactory();
        using var candidate = NewCookieClient(factory);
        const string email = "mfa-lockout@example.com";
        const string password = "Mfa-Lockout-Password-2026!";
        await RegisterAndVerifyAsync(factory, candidate, email, password);

        var enrollment = await candidate.PostAsJsonAsync(
            "/api/v1/auth/mfa/enroll", new MfaEnrollmentRequest(password));
        var payload = await enrollment.Content.ReadFromJsonAsync<MfaEnrollmentResponse>();
        Assert.NotNull(payload);
        var step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / TotpAuthenticator.PeriodSeconds;
        var validWindowCodes = new HashSet<string>
        {
            TotpAuthenticator.GenerateCode(payload.ManualEntryKey, step - 1),
            TotpAuthenticator.GenerateCode(payload.ManualEntryKey, step),
            TotpAuthenticator.GenerateCode(payload.ManualEntryKey, step + 1),
            TotpAuthenticator.GenerateCode(payload.ManualEntryKey, step + 2)
        };
        var invalidCodeNumber = 0;
        var invalidCode = "000000";
        while (validWindowCodes.Contains(invalidCode))
        {
            invalidCodeNumber++;
            invalidCode = invalidCodeNumber.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        }

        var enable = await candidate.PostAsJsonAsync(
            "/api/v1/auth/mfa/enable",
            new MfaEnableRequest(TotpAuthenticator.GenerateCode(payload.ManualEntryKey, step)));
        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);

        await candidate.PostAsync("/api/v1/auth/logout", null);
        using var anonymous = factory.CreateClient();
        HttpResponseMessage? lastFailure = null;
        for (var i = 0; i < 5; i++)
        {
            lastFailure = await anonymous.PostAsJsonAsync(
                "/api/v1/auth/login",
                new LoginAccountRequest(email, password, TotpCode: invalidCode));
        }

        Assert.NotNull(lastFailure);
        Assert.Equal(HttpStatusCode.Unauthorized, lastFailure.StatusCode);
        var locked = await anonymous.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginAccountRequest(email, password, TotpCode: TotpAuthenticator.GenerateCode(payload.ManualEntryKey, step + 1)));
        Assert.Equal((HttpStatusCode)429, locked.StatusCode);
    }

    private static ApplyMateApiFactory NewFactory() =>
        new(configOverrides: new Dictionary<string, string?>
        {
            ["Security:RequireAuthentication"] = "true",
            ["APPLYMATE_EXTENSION_ID"] = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
        });

    private static HttpClient NewCookieClient(ApplyMateApiFactory factory)
    {
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            HandleCookies = true
        });
        client.DefaultRequestHeaders.Add("X-ApplyMate-Request", "1");
        return client;
    }

    private static async Task RegisterAndVerifyAsync(
        ApplyMateApiFactory factory,
        HttpClient candidate,
        string email,
        string password)
    {
        var registration = await candidate.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterAccountRequest("MFA Candidate", email, password));
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);

        var verificationEmail = factory.EmailSender.Messages.Last(x =>
            string.Equals(x.Recipient, email, StringComparison.OrdinalIgnoreCase) &&
            x.Subject.Contains("Verify", StringComparison.OrdinalIgnoreCase));
        var match = System.Text.RegularExpressions.Regex.Match(
            verificationEmail.TextBody,
            @"verifyEmail=([A-Za-z0-9_-]+)");
        Assert.True(match.Success, "The verification email should contain a single-use token.");

        var verified = await candidate.PostAsJsonAsync(
            "/api/v1/auth/email/verify",
            new VerifyEmailRequest(match.Groups[1].Value));
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
    }
}
