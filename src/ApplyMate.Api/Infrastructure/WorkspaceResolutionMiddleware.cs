using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

/// <summary>Applies authenticated workspace isolation before endpoint services resolve their data.</summary>
public sealed class WorkspaceResolutionMiddleware(RequestDelegate next, IConfiguration configuration, IHostEnvironment environment)
{
    public async Task InvokeAsync(HttpContext context, WorkspaceContext workspace, AppDbContext db)
    {
        var path = context.Request.Path;
        var isPublicEndpoint =
            path.StartsWithSegments("/health") ||
            path.StartsWithSegments("/openapi") ||
            path.StartsWithSegments("/api/v1/auth/register") ||
            path.StartsWithSegments("/api/v1/auth/login") ||
            path.StartsWithSegments("/api/v1/auth/logout") ||
            path.StartsWithSegments("/api/v1/auth/status") ||
            path.StartsWithSegments("/api/v1/auth/email/verification/resend") ||
            path.StartsWithSegments("/api/v1/auth/email/verify") ||
            path.StartsWithSegments("/api/v1/auth/password/forgot") ||
            path.StartsWithSegments("/api/v1/auth/password/reset");

        var requireAuthentication = configuration.GetValue<bool?>("Security:RequireAuthentication")
            ?? (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"));

        // A password-derived version lets us revoke all older cookies without adding a
        // separate session table or storing bearer tokens in the database.
        if (!isPublicEndpoint && context.User.Identity?.IsAuthenticated == true)
        {
            var rawUserId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var rawWorkspaceId = context.User.FindFirstValue("workspace_id");
            var claimedVersion = context.User.FindFirstValue("auth_version");
            var userId = Guid.Empty;
            var claimedWorkspaceId = Guid.Empty;
            var validIds = Guid.TryParse(rawUserId, out userId) &&
                           Guid.TryParse(rawWorkspaceId, out claimedWorkspaceId);
            var account = validIds
                ? await db.UserAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId, context.RequestAborted)
                : null;

            if (account is null ||
                account.WorkspaceId != claimedWorkspaceId ||
                !string.Equals(claimedVersion, AccountService.GetAuthVersion(account.PasswordHash), StringComparison.Ordinal))
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new ApiErrorResponse(
                    "Your sign-in session is no longer valid. Please sign in again.",
                    "SESSION_REVOKED",
                    context.Items[CorrelationIdMiddleware.HeaderName]?.ToString() ?? context.TraceIdentifier));
                return;
            }

            if (account.EmailVerifiedAtUtc is null)
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new ApiErrorResponse(
                    "Verify your email address before accessing your workspace.",
                    "EMAIL_NOT_VERIFIED",
                    context.Items[CorrelationIdMiddleware.HeaderName]?.ToString() ?? context.TraceIdentifier));
                return;
            }

            workspace.UseWorkspace(account.WorkspaceId);
        }

        if (!isPublicEndpoint && requireAuthentication)
        {
            if (context.User.Identity?.IsAuthenticated == true)
            {
                var rawWorkspaceId = context.User.FindFirstValue("workspace_id");
                if (!Guid.TryParse(rawWorkspaceId, out var workspaceId))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }

                workspace.UseWorkspace(workspaceId);
            }
            else
            {
                var origin = context.Request.Headers["Origin"].FirstOrDefault();
                var isExtensionOrigin = origin?.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) == true;
                var providedKey = context.Request.Headers["X-ApplyMate-Key"].FirstOrDefault();
                UserAccount? account = null;

                if (isExtensionOrigin && !string.IsNullOrWhiteSpace(providedKey))
                {
                    var keyHash = Convert.ToHexString(
                        SHA256.HashData(Encoding.UTF8.GetBytes(providedKey.Trim()))).ToLowerInvariant();
                    account = await db.UserAccounts.AsNoTracking()
                        .FirstOrDefaultAsync(x => x.ExtensionApiKeyHash == keyHash, context.RequestAborted);
                }

                if (account is null)
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await context.Response.WriteAsJsonAsync(new ApiErrorResponse(
                        "Sign in to access your candidate workspace. Chrome extension requests require a workspace-scoped extension key.",
                        "AUTHENTICATION_REQUIRED",
                        context.Items[CorrelationIdMiddleware.HeaderName]?.ToString() ?? context.TraceIdentifier));
                    return;
                }

                workspace.UseWorkspace(account.WorkspaceId);
                context.Items["WorkspaceApiKeyAuthenticated"] = true;
            }

            // Cookie-authenticated writes require a non-simple header in addition to same-site
            // cookies and the exact-origin CORS policy. Extension keys are scoped to one workspace.
            if (context.Items["WorkspaceApiKeyAuthenticated"] is not true &&
                !HttpMethods.IsGet(context.Request.Method) &&
                !HttpMethods.IsHead(context.Request.Method) &&
                !HttpMethods.IsOptions(context.Request.Method) &&
                !string.Equals(context.Request.Headers["X-ApplyMate-Request"], "1", StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new ApiErrorResponse(
                    "The request is missing the required anti-CSRF header.",
                    "CSRF_HEADER_REQUIRED",
                    context.Items[CorrelationIdMiddleware.HeaderName]?.ToString() ?? context.TraceIdentifier));
                return;
            }
        }
        else if (context.User.Identity?.IsAuthenticated == true)
        {
            var rawWorkspaceId = context.User.FindFirstValue("workspace_id");
            if (Guid.TryParse(rawWorkspaceId, out var workspaceId))
                workspace.UseWorkspace(workspaceId);
        }

        await next(context);
    }
}
