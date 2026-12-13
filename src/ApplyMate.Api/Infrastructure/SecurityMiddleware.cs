using System.Security.Cryptography;
using System.Text;

namespace ApplyMate.Api;

public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Permitted-Cross-Domain-Policies"] = "none";
            headers["Cache-Control"] = "no-store";
            return Task.CompletedTask;
        });

        await next(context);
    }
}

public sealed class WorkspaceAuthMiddleware(RequestDelegate next, IConfiguration configuration, ILogger<WorkspaceAuthMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (HttpMethods.IsOptions(context.Request.Method) ||
            !context.Request.Path.StartsWithSegments("/api") ||
            context.Request.Path.StartsWithSegments("/api/v1/auth") ||
            context.User.Identity?.IsAuthenticated == true ||
            context.Items["WorkspaceApiKeyAuthenticated"] is true)
        {
            await next(context);
            return;
        }

        var configuredKey = GetConfiguredWorkspaceKey(configuration);
        var origin = context.Request.Headers["Origin"].FirstOrDefault();
        var isExtensionOrigin = origin?.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) == true;
        var configuredWebOrigin = configuration["APPLYMATE_WEB_ORIGIN"]?.Trim();
        var isLocalWebOrigin =
            string.Equals(origin, "http://localhost:3000", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(origin, "http://127.0.0.1:3000", StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(configuredWebOrigin) &&
             string.Equals(origin, configuredWebOrigin, StringComparison.OrdinalIgnoreCase));

        // The browser dashboard cannot hold a server-side workspace secret. Its access is
        // limited by the exact local CORS allowlist. Extension callers are separately keyed.
        if (isLocalWebOrigin)
        {
            await next(context);
            return;
        }

        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            if (isExtensionOrigin)
            {
                var correlationId = context.Items[CorrelationIdMiddleware.HeaderName]?.ToString() ?? context.TraceIdentifier;
                logger.LogWarning("Rejected extension API request because APPLYMATE_API_KEY is not configured. CorrelationId={CorrelationId}", correlationId);
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsJsonAsync(new ApiErrorResponse(
                    "Chrome extension access requires APPLYMATE_API_KEY. Configure the workspace key and enter the same key in extension settings.",
                    "EXTENSION_AUTH_NOT_CONFIGURED",
                    correlationId));
                return;
            }

            await next(context);
            return;
        }

        var providedKey = context.Request.Headers["X-ApplyMate-Key"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(providedKey))
        {
            var auth = context.Request.Headers.Authorization.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                providedKey = auth["Bearer ".Length..].Trim();
        }

        if (!ConstantTimeEquals(configuredKey, providedKey))
        {
            var correlationId = context.Items[CorrelationIdMiddleware.HeaderName]?.ToString() ?? context.TraceIdentifier;
            logger.LogWarning("Unauthorized API request rejected. Path={Path} CorrelationId={CorrelationId}",
                context.Request.Path, correlationId);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new ApiErrorResponse(
                "Workspace API key is missing or invalid. Provide X-ApplyMate-Key header.",
                "UNAUTHORIZED",
                correlationId));
            return;
        }

        await next(context);
    }

    public static string? GetConfiguredWorkspaceKey(IConfiguration configuration)
    {
        var key = configuration["Security:ApiKey"];
        if (string.IsNullOrWhiteSpace(key))
            key = configuration["APPLYMATE_API_KEY"];
        return string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    }

    private static bool ConstantTimeEquals(string expected, string? actual)
    {
        if (string.IsNullOrEmpty(actual)) return false;
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(actual);
        return expectedBytes.Length == actualBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }
}
