using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace ApplyMate.Api;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth").WithTags("Authentication");

        group.MapGet("/status", (
            IConfiguration configuration,
            IHostEnvironment environment,
            IEmailSender emailSender,
            MfaSecretProtector mfaSecretProtector) =>
        {
            var required = configuration.GetValue<bool?>("Security:RequireAuthentication")
                ?? (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"));
            return Results.Ok(new
            {
                authenticationRequired = required,
                registrationEnabled = emailSender.IsConfigured,
                emailVerificationRequired = true,
                passwordRecoveryEnabled = emailSender.IsConfigured,
                mfaAvailable = mfaSecretProtector.IsConfigured
            });
        }).AllowAnonymous();

        group.MapPost("/extension-key", async (
            ClaimsPrincipal principal,
            AccountService accounts,
            CancellationToken ct) =>
        {
            var rawId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(rawId, out var userId)) return Results.Unauthorized();
            var key = await accounts.GenerateExtensionApiKeyAsync(userId, ct);
            return Results.Ok(new { apiKey = key, warning = "Copy this key now. It is shown only once; generating another key invalidates the previous key." });
        });

        group.MapPost("/register", async (
            RegisterAccountRequest request,
            AccountService accounts,
            IEmailSender emailSender,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            if (!emailSender.IsConfigured)
                return Results.Json(new { error = "Email delivery is not configured. Configure Resend before enabling candidate registration.", code = "EMAIL_DELIVERY_NOT_CONFIGURED" },
                    statusCode: StatusCodes.Status503ServiceUnavailable);

            try
            {
                var (account, profile, token) = await accounts.RegisterAsync(request, ct);
                var verifyUrl = BuildActionUrl(configuration, "verifyEmail", token);
                await emailSender.SendAsync(
                    account.Email,
                    "Verify your ApplyMate email address",
                    $"<p>Hello {System.Net.WebUtility.HtmlEncode(profile.FullName)},</p><p>Verify your email address to activate your ApplyMate workspace.</p><p><a href=\"{verifyUrl}\">Verify email address</a></p><p>This link expires in 24 hours and can only be used once.</p>",
                    $"Hello {profile.FullName},\n\nVerify your ApplyMate email address: {verifyUrl}\n\nThis link expires in 24 hours and can only be used once.",
                    ct);

                return Results.Created("/api/v1/auth/me",
                    new { email = account.Email, verificationRequired = true, message = "Check your inbox to verify your email address." });
            }
            catch (DuplicateAccountException ex)
            {
                return Results.Conflict(new { error = ex.Message, code = "ACCOUNT_EXISTS" });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message, code = "VALIDATION_ERROR" });
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && (ex is EmailDeliveryException or HttpRequestException or TaskCanceledException))
            {
                loggerFactory.CreateLogger("ApplyMate.AuthEndpoints").LogWarning(ex, "Verification message could not be delivered after account registration.");
                return Results.Json(new { error = "Your account was created, but the verification email could not be delivered. Use Resend verification after checking the email configuration.", code = "EMAIL_DELIVERY_FAILED" },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        }).AllowAnonymous();

        group.MapPost("/login", async (
            LoginAccountRequest request,
            AccountService accounts,
            HttpContext context,
            CancellationToken ct) =>
        {
            var account = await accounts.AuthenticateAsync(request, ct);
            if (account is null)
                return Results.Json(new { error = "Email or password is incorrect.", code = "INVALID_CREDENTIALS" },
                    statusCode: StatusCodes.Status401Unauthorized);
            if (account.EmailVerifiedAtUtc is null)
                return Results.Json(new { error = "Verify your email address before signing in.", code = "EMAIL_NOT_VERIFIED" },
                    statusCode: StatusCodes.Status403Forbidden);

            if (account.MfaEnabledAtUtc is not null)
            {
                try
                {
                    var mfaResult = await accounts.VerifyMfaForLoginAsync(
                        account.Id, request.TotpCode, request.RecoveryCode, ct);
                    if (mfaResult != MfaVerificationResult.Valid)
                        return MfaFailure(mfaResult);
                }
                catch (MfaSecretUnavailableException ex)
                {
                    return MfaSecretUnavailable(ex);
                }
            }
            else
            {
                await accounts.RecordSuccessfulLoginAsync(account.Id, ct);
            }

            await SignInAsync(context, account);
            return Results.Ok(await accounts.GetCurrentAsync(account.Id, ct));
        }).AllowAnonymous();

        group.MapPost("/email/verification/resend", async (
            EmailAddressRequest request,
            AccountService accounts,
            IEmailSender emailSender,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            if (!emailSender.IsConfigured)
                return Results.Json(new { error = "Email delivery is not configured.", code = "EMAIL_DELIVERY_NOT_CONFIGURED" },
                    statusCode: StatusCodes.Status503ServiceUnavailable);

            try
            {
                var issued = await accounts.CreateEmailVerificationTokenAsync(request.Email, ct);
                if (issued is not null)
                {
                    var url = BuildActionUrl(configuration, "verifyEmail", issued.Token);
                    await emailSender.SendAsync(
                        issued.Account.Email,
                        "Verify your ApplyMate email address",
                        $"<p>Verify your ApplyMate email address:</p><p><a href=\"{url}\">Verify email address</a></p><p>This link expires in 24 hours and can only be used once.</p>",
                        $"Verify your ApplyMate email address: {url}\n\nThis link expires in 24 hours and can only be used once.",
                        ct);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && (ex is EmailDeliveryException or HttpRequestException or TaskCanceledException))
            {
                loggerFactory.CreateLogger("ApplyMate.AuthEndpoints").LogWarning(ex, "Email verification resend could not be delivered.");
            }

            return Results.Accepted(value: new { message = "If the address belongs to an unverified account, a verification email will be sent." });
        }).AllowAnonymous();

        group.MapPost("/email/verify", async (
            VerifyEmailRequest request,
            AccountService accounts,
            HttpContext context,
            CancellationToken ct) =>
        {
            try
            {
                var account = await accounts.VerifyEmailAsync(request.Token, ct);
                await SignInAsync(context, account);
                var current = await accounts.GetCurrentAsync(account.Id, ct);
                return Results.Ok(current);
            }
            catch (InvalidAccountTokenException)
            {
                return Results.BadRequest(new { error = "This verification link is invalid, expired, or already used.", code = "INVALID_OR_EXPIRED_TOKEN" });
            }
        }).AllowAnonymous();

        group.MapPost("/password/forgot", async (
            EmailAddressRequest request,
            AccountService accounts,
            IEmailSender emailSender,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            if (!emailSender.IsConfigured)
                return Results.Json(new { error = "Email delivery is not configured.", code = "EMAIL_DELIVERY_NOT_CONFIGURED" },
                    statusCode: StatusCodes.Status503ServiceUnavailable);

            try
            {
                var issued = await accounts.CreatePasswordResetTokenAsync(request.Email, ct);
                if (issued is not null)
                {
                    var url = BuildActionUrl(configuration, "resetPassword", issued.Token);
                    await emailSender.SendAsync(
                        issued.Account.Email,
                        "Reset your ApplyMate password",
                        $"<p>A password reset was requested for your ApplyMate account.</p><p><a href=\"{url}\">Reset password</a></p><p>This link expires in one hour and can only be used once. Ignore this email if you did not request the reset.</p>",
                        $"Reset your ApplyMate password: {url}\n\nThis link expires in one hour and can only be used once. Ignore this email if you did not request the reset.",
                        ct);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && (ex is EmailDeliveryException or HttpRequestException or TaskCanceledException))
            {
                // Keep the response identical for known and unknown addresses.
                loggerFactory.CreateLogger("ApplyMate.AuthEndpoints").LogWarning(ex, "Password reset email could not be delivered.");
            }

            return Results.Accepted(value: new { message = "If a verified account exists for that address, password reset instructions will be sent." });
        }).AllowAnonymous();

        group.MapPost("/password/reset", async (
            ResetPasswordRequest request,
            AccountService accounts,
            CancellationToken ct) =>
        {
            try
            {
                await accounts.ResetPasswordAsync(request.Token, request.NewPassword, ct);
                return Results.NoContent();
            }
            catch (InvalidAccountTokenException)
            {
                return Results.BadRequest(new { error = "This password reset link is invalid, expired, or already used.", code = "INVALID_OR_EXPIRED_TOKEN" });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message, code = "VALIDATION_ERROR" });
            }
        }).AllowAnonymous();

        group.MapPost("/password/change", async (
            ChangePasswordRequest request,
            ClaimsPrincipal principal,
            AccountService accounts,
            HttpContext context,
            CancellationToken ct) =>
        {
            var rawId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(rawId, out var userId)) return Results.Unauthorized();

            try
            {
                var account = await accounts.ChangePasswordAsync(userId, request, ct);
                // Re-issue only this browser's cookie with the new auth version. Other sessions
                // still carry the old version and are rejected by WorkspaceResolutionMiddleware.
                await SignInAsync(context, account);
                return Results.NoContent();
            }
            catch (InvalidCurrentPasswordException)
            {
                return Results.BadRequest(new { error = "Current password is incorrect.", code = "CURRENT_PASSWORD_INVALID" });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message, code = "VALIDATION_ERROR" });
            }
        });

        group.MapPost("/mfa/enroll", async (
            MfaEnrollmentRequest request,
            ClaimsPrincipal principal,
            AccountService accounts,
            CancellationToken ct) =>
        {
            var rawId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(rawId, out var userId)) return Results.Unauthorized();
            try
            {
                return Results.Ok(await accounts.BeginMfaEnrollmentAsync(userId, request.CurrentPassword, ct));
            }
            catch (InvalidCurrentPasswordException)
            {
                return Results.BadRequest(new { error = "Current password is incorrect.", code = "CURRENT_PASSWORD_INVALID" });
            }
            catch (MfaNotConfiguredException ex)
            {
                return Results.Json(new { error = ex.Message, code = "MFA_NOT_CONFIGURED" }, statusCode: StatusCodes.Status503ServiceUnavailable);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message, code = "MFA_ALREADY_ENABLED" });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message, code = "VALIDATION_ERROR" });
            }
        });

        group.MapPost("/mfa/enable", async (
            MfaEnableRequest request,
            ClaimsPrincipal principal,
            AccountService accounts,
            HttpContext context,
            CancellationToken ct) =>
        {
            var rawId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(rawId, out var userId)) return Results.Unauthorized();
            try
            {
                var recoveryCodes = await accounts.ConfirmMfaEnrollmentAsync(userId, request.Code, ct);
                var updatedAccount = await accounts.GetAccountForAuthenticationAsync(userId, ct);
                if (updatedAccount is null) return Results.Unauthorized();
                await SignInAsync(context, updatedAccount);
                return Results.Ok(recoveryCodes);
            }
            catch (InvalidMfaCodeException ex)
            {
                return Results.BadRequest(new { error = ex.Message, code = "MFA_INVALID_CODE" });
            }
            catch (MfaSecretUnavailableException ex)
            {
                return MfaSecretUnavailable(ex);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message, code = "MFA_ALREADY_ENABLED" });
            }
            catch (MfaNotConfiguredException ex)
            {
                return Results.Json(new { error = ex.Message, code = "MFA_NOT_CONFIGURED" }, statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });

        group.MapPost("/mfa/disable", async (
            MfaFactorRequest request,
            ClaimsPrincipal principal,
            AccountService accounts,
            HttpContext context,
            CancellationToken ct) =>
        {
            var rawId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(rawId, out var userId)) return Results.Unauthorized();
            try
            {
                await accounts.DisableMfaAsync(userId, request, ct);
                var updatedAccount = await accounts.GetAccountForAuthenticationAsync(userId, ct);
                if (updatedAccount is null) return Results.Unauthorized();
                await SignInAsync(context, updatedAccount);
                return Results.NoContent();
            }
            catch (InvalidCurrentPasswordException)
            {
                return Results.BadRequest(new { error = "Current password is incorrect.", code = "CURRENT_PASSWORD_INVALID" });
            }
            catch (MfaAuthenticationException ex)
            {
                return MfaFailure(ex.Result);
            }
            catch (MfaSecretUnavailableException ex)
            {
                return MfaSecretUnavailable(ex);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message, code = "VALIDATION_ERROR" });
            }
        });

        group.MapPost("/mfa/recovery-codes/rotate", async (
            MfaFactorRequest request,
            ClaimsPrincipal principal,
            AccountService accounts,
            CancellationToken ct) =>
        {
            var rawId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(rawId, out var userId)) return Results.Unauthorized();
            try
            {
                return Results.Ok(await accounts.RegenerateMfaRecoveryCodesAsync(userId, request, ct));
            }
            catch (InvalidCurrentPasswordException)
            {
                return Results.BadRequest(new { error = "Current password is incorrect.", code = "CURRENT_PASSWORD_INVALID" });
            }
            catch (MfaAuthenticationException ex)
            {
                return MfaFailure(ex.Result);
            }
            catch (MfaSecretUnavailableException ex)
            {
                return MfaSecretUnavailable(ex);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message, code = "VALIDATION_ERROR" });
            }
        });

        group.MapPost("/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).AllowAnonymous();

        group.MapPost("/delete", async (
            DeleteAccountRequest request,
            ClaimsPrincipal principal,
            AccountService accounts,
            DataManagementService dataManagement,
            HttpContext context,
            CancellationToken ct) =>
        {
            var rawId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(rawId, out var userId)) return Results.Unauthorized();

            try
            {
                await accounts.DeleteAccountAsync(userId, request, dataManagement, ct);
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return Results.NoContent();
            }
            catch (InvalidCurrentPasswordException)
            {
                return Results.BadRequest(new { error = "Current password is incorrect.", code = "CURRENT_PASSWORD_INVALID" });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message, code = "VALIDATION_ERROR" });
            }
        });

        group.MapGet("/me", async (
            ClaimsPrincipal principal,
            AccountService accounts,
            CancellationToken ct) =>
        {
            var rawId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(rawId, out var userId))
                return Results.Ok(new { authenticated = false });

            var account = await accounts.GetCurrentAsync(userId, ct);
            return account is null
                ? Results.Ok(new { authenticated = false })
                : Results.Ok(account);
        }).AllowAnonymous();

        return app;
    }


    private static IResult MfaSecretUnavailable(MfaSecretUnavailableException exception) =>
        Results.Json(
            new { error = exception.Message, code = "MFA_SECRET_UNAVAILABLE" },
            statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult MfaFailure(MfaVerificationResult result) => result switch
    {
        MfaVerificationResult.Required => Results.Json(
            new { error = "Enter the six-digit authenticator code or an unused recovery code.", code = "MFA_REQUIRED" },
            statusCode: StatusCodes.Status401Unauthorized),
        MfaVerificationResult.Locked => Results.Json(
            new { error = "Too many invalid authenticator attempts. Try again in 10 minutes.", code = "MFA_LOCKED" },
            statusCode: StatusCodes.Status429TooManyRequests),
        _ => Results.Json(
            new { error = "The authenticator or recovery code is invalid or has already been used.", code = "MFA_INVALID" },
            statusCode: StatusCodes.Status401Unauthorized)
    };

    private static string BuildActionUrl(IConfiguration configuration, string parameter, string token)
    {
        var publicBaseUrl = configuration["Email:PublicBaseUrl"]?.Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(publicBaseUrl) ||
            !Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out _))
            throw new EmailDeliveryNotConfiguredException();

        return $"{publicBaseUrl}/?{parameter}={Uri.EscapeDataString(token)}";
    }

    private sealed class AuthEndpointsMarker;
    private static Task SignInAsync(HttpContext context, UserAccount account)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, account.Id.ToString()),
            new Claim(ClaimTypes.Email, account.Email),
            new Claim("workspace_id", account.WorkspaceId.ToString()),
            new Claim("auth_version", AccountService.GetAuthVersion(account))
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        return context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties
            {
                IsPersistent = true,
                AllowRefresh = true,
                ExpiresUtc = DateTimeOffset.UtcNow.AddDays(14)
            });
    }
}
