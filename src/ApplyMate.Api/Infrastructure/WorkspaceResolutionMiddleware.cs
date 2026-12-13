using System.Security.Claims;

namespace ApplyMate.Api;

/// <summary>Applies authenticated workspace isolation before endpoint services resolve DbContext.</summary>
public sealed class WorkspaceResolutionMiddleware(RequestDelegate next, IConfiguration configuration, IHostEnvironment environment)
{
    public async Task InvokeAsync(HttpContext context, WorkspaceContext workspace)
    {
        var path = context.Request.Path;
        var isPublicEndpoint =
            path.StartsWithSegments("/health") ||
            path.StartsWithSegments("/openapi") ||
            path.StartsWithSegments("/api/v1/auth");

        var requireAuthentication = configuration.GetValue<bool?>("Security:RequireAuthentication")
            ?? (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"));

        if (!isPublicEndpoint && requireAuthentication)
        {
            if (context.User.Identity?.IsAuthenticated != true)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new ApiErrorResponse(
                    "Sign in to access your candidate workspace.",
                    "AUTHENTICATION_REQUIRED",
                    context.Items[CorrelationIdMiddleware.HeaderName]?.ToString() ?? context.TraceIdentifier));
                return;
            }

            var rawWorkspaceId = context.User.FindFirstValue("workspace_id");
            if (!Guid.TryParse(rawWorkspaceId, out var workspaceId))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            workspace.UseWorkspace(workspaceId);
            if (!HttpMethods.IsGet(context.Request.Method) &&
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
