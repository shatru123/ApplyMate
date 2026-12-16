using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ApplyMate.Api.Tests;

public sealed class AccountEmailSecurityTests
{
    [Fact]
    public async Task Registration_requires_email_verification_before_workspace_access_and_verification_is_single_use()
    {
        using var factory = NewFactory();
        using var candidate = NewCookieClient(factory);

        var registration = await candidate.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterAccountRequest("Email Candidate", "email-candidate@example.com", "Email-Candidate-Pass-2026!"));
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);

        var unverifiedLogin = await candidate.PostAsJsonAsync("/api/v1/auth/login",
            new LoginAccountRequest("email-candidate@example.com", "Email-Candidate-Pass-2026!"));
        Assert.Equal(HttpStatusCode.Forbidden, unverifiedLogin.StatusCode);
        var loginError = await unverifiedLogin.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("EMAIL_NOT_VERIFIED", loginError.GetProperty("code").GetString());

        var token = GetToken(factory, "email-candidate@example.com", "Verify");
        var verified = await candidate.PostAsJsonAsync("/api/v1/auth/email/verify", new VerifyEmailRequest(token));
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);

        var profile = await candidate.GetAsync("/api/v1/candidate/profile");
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);

        var replay = await candidate.PostAsJsonAsync("/api/v1/auth/email/verify", new VerifyEmailRequest(token));
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
    }

    [Fact]
    public async Task Resending_verification_replaces_the_old_token_and_expired_tokens_are_rejected()
    {
        using var factory = NewFactory();
        using var candidate = NewCookieClient(factory);

        var registration = await candidate.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterAccountRequest("Resend Candidate", "resend@example.com", "Resend-Candidate-Pass-2026!"));
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        var oldToken = GetToken(factory, "resend@example.com", "Verify");
        var messagesAfterRegistration = factory.EmailSender.Messages.Count;

        var throttledResend = await candidate.PostAsJsonAsync("/api/v1/auth/email/verification/resend",
            new EmailAddressRequest("resend@example.com"));
        Assert.Equal(HttpStatusCode.Accepted, throttledResend.StatusCode);
        Assert.Equal(messagesAfterRegistration, factory.EmailSender.Messages.Count);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var account = await db.UserAccounts.SingleAsync(x => x.NormalizedEmail == "RESEND@EXAMPLE.COM");
            account.LastVerificationEmailRequestedAtUtc = DateTime.UtcNow.AddMinutes(-3);
            await db.SaveChangesAsync();
        }

        var resend = await candidate.PostAsJsonAsync("/api/v1/auth/email/verification/resend",
            new EmailAddressRequest("resend@example.com"));
        Assert.Equal(HttpStatusCode.Accepted, resend.StatusCode);
        var newToken = GetToken(factory, "resend@example.com", "Verify");
        Assert.NotEqual(oldToken, newToken);

        var oldTokenResult = await candidate.PostAsJsonAsync("/api/v1/auth/email/verify",
            new VerifyEmailRequest(oldToken));
        Assert.Equal(HttpStatusCode.BadRequest, oldTokenResult.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var account = await db.UserAccounts.SingleAsync(x => x.NormalizedEmail == "RESEND@EXAMPLE.COM");
            account.EmailVerificationExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        var expired = await candidate.PostAsJsonAsync("/api/v1/auth/email/verify",
            new VerifyEmailRequest(newToken));
        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
    }

    [Fact]
    public async Task Password_reset_is_enumeration_safe_single_use_and_revokes_sessions_and_extension_keys()
    {
        using var factory = NewFactory();
        using var firstBrowser = NewCookieClient(factory);
        using var secondBrowser = NewCookieClient(factory);

        const string email = "reset-candidate@example.com";
        const string oldPassword = "Reset-Candidate-Old-2026!";
        const string newPassword = "Reset-Candidate-New-2027!";

        var registration = await firstBrowser.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterAccountRequest("Reset Candidate", email, oldPassword));
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        var verifyToken = GetToken(factory, email, "Verify");
        var verification = await firstBrowser.PostAsJsonAsync("/api/v1/auth/email/verify",
            new VerifyEmailRequest(verifyToken));
        Assert.Equal(HttpStatusCode.OK, verification.StatusCode);

        var secondLogin = await secondBrowser.PostAsJsonAsync("/api/v1/auth/login",
            new LoginAccountRequest(email, oldPassword));
        Assert.Equal(HttpStatusCode.OK, secondLogin.StatusCode);

        var keyResponse = await firstBrowser.PostAsync("/api/v1/auth/extension-key", null);
        Assert.Equal(HttpStatusCode.OK, keyResponse.StatusCode);
        var keyPayload = await keyResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var oldExtensionKey = keyPayload.GetProperty("apiKey").GetString();
        Assert.False(string.IsNullOrWhiteSpace(oldExtensionKey));

        using var anonymous = factory.CreateClient();
        var knownReset = await anonymous.PostAsJsonAsync("/api/v1/auth/password/forgot",
            new EmailAddressRequest(email));
        var unknownReset = await anonymous.PostAsJsonAsync("/api/v1/auth/password/forgot",
            new EmailAddressRequest("not-registered@example.com"));
        Assert.Equal(HttpStatusCode.Accepted, knownReset.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, unknownReset.StatusCode);
        var knownMessage = await knownReset.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var unknownMessage = await unknownReset.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal(knownMessage.GetProperty("message").GetString(), unknownMessage.GetProperty("message").GetString());

        var messagesAfterFirstResetRequest = factory.EmailSender.Messages.Count;
        var throttledReset = await anonymous.PostAsJsonAsync("/api/v1/auth/password/forgot",
            new EmailAddressRequest(email));
        Assert.Equal(HttpStatusCode.Accepted, throttledReset.StatusCode);
        var throttledMessage = await throttledReset.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal(knownMessage.GetProperty("message").GetString(), throttledMessage.GetProperty("message").GetString());
        Assert.Equal(messagesAfterFirstResetRequest, factory.EmailSender.Messages.Count);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var account = await db.UserAccounts.SingleAsync(x => x.NormalizedEmail == "RESET-CANDIDATE@EXAMPLE.COM");
            account.LastPasswordResetEmailRequestedAtUtc = DateTime.UtcNow.AddMinutes(-3);
            await db.SaveChangesAsync();
        }

        var allowedReset = await anonymous.PostAsJsonAsync("/api/v1/auth/password/forgot",
            new EmailAddressRequest(email));
        Assert.Equal(HttpStatusCode.Accepted, allowedReset.StatusCode);
        Assert.Equal(messagesAfterFirstResetRequest + 1, factory.EmailSender.Messages.Count);

        var resetToken = GetToken(factory, email, "Reset");
        var reset = await anonymous.PostAsJsonAsync("/api/v1/auth/password/reset",
            new ResetPasswordRequest(resetToken, newPassword));
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        var staleBrowser = await secondBrowser.GetAsync("/api/v1/candidate/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, staleBrowser.StatusCode);

        using var extensionClient = factory.CreateClient();
        extensionClient.DefaultRequestHeaders.Add("Origin", "chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
        extensionClient.DefaultRequestHeaders.Add("X-ApplyMate-Key", oldExtensionKey);
        var revokedExtension = await extensionClient.GetAsync("/api/v1/candidate/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, revokedExtension.StatusCode);

        var replay = await anonymous.PostAsJsonAsync("/api/v1/auth/password/reset",
            new ResetPasswordRequest(resetToken, "Yet-Another-Password-2027!"));
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);

        using var oldLogin = factory.CreateClient();
        var oldLoginResponse = await oldLogin.PostAsJsonAsync("/api/v1/auth/login",
            new LoginAccountRequest(email, oldPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, oldLoginResponse.StatusCode);

        using var newLogin = NewCookieClient(factory);
        var newLoginResponse = await newLogin.PostAsJsonAsync("/api/v1/auth/login",
            new LoginAccountRequest(email, newPassword));
        Assert.Equal(HttpStatusCode.OK, newLoginResponse.StatusCode);
    }

    [Fact]
    public async Task Concurrent_password_reset_requests_send_at_most_one_email_per_cooldown()
    {
        using var factory = NewFactory();
        using var candidate = NewCookieClient(factory);
        const string email = "concurrent-reset@example.com";

        var registration = await candidate.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterAccountRequest("Concurrent Reset Candidate", email, "Concurrent-Reset-Pass-2026!"));
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        var verifyToken = GetToken(factory, email, "Verify");
        var verification = await candidate.PostAsJsonAsync("/api/v1/auth/email/verify",
            new VerifyEmailRequest(verifyToken));
        Assert.Equal(HttpStatusCode.OK, verification.StatusCode);

        var messagesBeforeResetRequests = factory.EmailSender.Messages.Count;
        using var anonymous = factory.CreateClient();
        var requests = Enumerable.Range(0, 5)
            .Select(_ => anonymous.PostAsJsonAsync("/api/v1/auth/password/forgot", new EmailAddressRequest(email)))
            .ToArray();

        var responses = await Task.WhenAll(requests);
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Accepted, response.StatusCode));
        Assert.Equal(messagesBeforeResetRequests + 1, factory.EmailSender.Messages.Count);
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

    private static string GetToken(ApplyMateApiFactory factory, string email, string subjectPart)
    {
        var message = factory.EmailSender.Messages.Last(x =>
            string.Equals(x.Recipient, email, StringComparison.OrdinalIgnoreCase) &&
            x.Subject.Contains(subjectPart, StringComparison.OrdinalIgnoreCase));
        var parameter = subjectPart.Equals("Reset", StringComparison.OrdinalIgnoreCase)
            ? "resetPassword"
            : "verifyEmail";
        var match = System.Text.RegularExpressions.Regex.Match(
            message.TextBody,
            parameter + @"=([A-Za-z0-9_-]+)");
        Assert.True(match.Success, $"Expected a {parameter} token in the captured email.");
        return match.Groups[1].Value;
    }
}
