using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace ApplyMate.Api;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth").WithTags("Authentication");

        group.MapGet("/status", (IConfiguration configuration, IHostEnvironment environment) =>
        {
            var required = configuration.GetValue<bool?>("Security:RequireAuthentication")
                ?? (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"));
            return Results.Ok(new { authenticationRequired = required, registrationEnabled = true });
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
            HttpContext context,
            CancellationToken ct) =>
        {
            try
            {
                var (account, profile) = await accounts.RegisterAsync(request, ct);
                await SignInAsync(context, account);
                return Results.Created("/api/v1/auth/me",
                    new CurrentAccountResponse(account.Id, account.WorkspaceId, account.Email, profile.FullName, account.CreatedAtUtc));
            }
            catch (DuplicateAccountException ex)
            {
                return Results.Conflict(new { error = ex.Message, code = "ACCOUNT_EXISTS" });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message, code = "VALIDATION_ERROR" });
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
            await SignInAsync(context, account);
            return Results.Ok(await accounts.GetCurrentAsync(account.Id, ct));
        }).AllowAnonymous();

        group.MapPost("/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).AllowAnonymous();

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

    private static Task SignInAsync(HttpContext context, UserAccount account)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, account.Id.ToString()),
            new Claim(ClaimTypes.Email, account.Email),
            new Claim("workspace_id", account.WorkspaceId.ToString())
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
