using System.Threading.RateLimiting;
using ApplyMate.Api;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

if (args.Contains("--healthcheck", StringComparer.OrdinalIgnoreCase))
{
    using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    try
    {
        using var resp = await hc.GetAsync("http://127.0.0.1:8080/health");
        return resp.IsSuccessStatusCode ? 0 : 1;
    }
    catch
    {
        return 1;
    }
}

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 100 * 1024 * 1024;
});

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 12 * 1024 * 1024;
});

builder.Services.AddAuthentication(Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "ApplyMate.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")
            ? Microsoft.AspNetCore.Http.CookieSecurePolicy.SameAsRequest
            : Microsoft.AspNetCore.Http.CookieSecurePolicy.Always;
        options.Cookie.SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax;
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });
builder.Services.AddScoped<WorkspaceContext>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddHttpClient<IEmailSender, ResendEmailSender>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        var correlationId = context.HttpContext.Items[CorrelationIdMiddleware.HeaderName]?.ToString()
            ?? context.HttpContext.TraceIdentifier;
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsJsonAsync(
            new ApiErrorResponse("Too many requests. Please slow down and try again.", "RATE_LIMITED", correlationId),
            ct);
    };

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        if (httpContext.Request.Path.StartsWithSegments("/health"))
            return RateLimitPartition.GetNoLimiter("health");

        var key = httpContext.Connection.RemoteIpAddress?.ToString() ?? "local";
        var isAuthentication = httpContext.Request.Path.StartsWithSegments("/api/v1/auth/login") ||
                               httpContext.Request.Path.StartsWithSegments("/api/v1/auth/register") ||
                               httpContext.Request.Path.StartsWithSegments("/api/v1/auth/password/change") ||
                               httpContext.Request.Path.StartsWithSegments("/api/v1/auth/email") ||
                               httpContext.Request.Path.StartsWithSegments("/api/v1/auth/password/forgot") ||
                               httpContext.Request.Path.StartsWithSegments("/api/v1/auth/password/reset");
        return RateLimitPartition.GetFixedWindowLimiter(
            key,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = isAuthentication ? 20 : 600,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = isAuthentication ? 0 : 20,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst
            });
    });
});

builder.Services.AddHttpClient<GeminiApiClient>(c => c.Timeout = TimeSpan.FromSeconds(60));
builder.Services.AddHttpClient("jobs", c => c.Timeout = TimeSpan.FromSeconds(20));

builder.Services.AddSingleton<DatabaseReadinessState>();
builder.Services.AddHostedService<DatabaseStartupService>();
builder.Services.AddHostedService<AutomaticJobDiscoveryService>();

builder.Services.AddScoped<AiAssistantService>();
builder.Services.AddScoped<ProfileService>();
builder.Services.AddScoped<IResumeProfileParser, ResumeProfileParser>();
builder.Services.AddSingleton<ResumeDocumentExporter>();
builder.Services.AddScoped<ResumeService>();

builder.Services.AddSingleton<IJobSourceProvider, GreenhouseJobProvider>();
builder.Services.AddSingleton<IJobSourceProvider, LeverJobProvider>();
builder.Services.AddSingleton<IJobSourceProvider, AshbyJobProvider>();
builder.Services.AddSingleton<IJobSourceProvider, SmartRecruitersJobProvider>();
builder.Services.AddSingleton<IJobSourceProvider, RemotiveJobProvider>();
builder.Services.AddSingleton<IJobSourceProvider, AdzunaJobProvider>();
builder.Services.AddSingleton<IJobSourceProvider, JoobleJobProvider>();
builder.Services.AddScoped<JobDiscoveryService>();
builder.Services.AddScoped<JobMatchingService>();

builder.Services.AddScoped<ApplicationService>();
builder.Services.AddScoped<InterviewPrepService>();
builder.Services.AddScoped<AnalyticsService>();
builder.Services.AddScoped<DataManagementService>();

if (builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddDbContext<AppDbContext>((sp, o) =>
    {
        var dbName = sp.GetRequiredService<IConfiguration>()["Testing:DatabaseName"] ?? "ApplyMateTests";
        o.UseInMemoryDatabase(dbName);
    });
}
else
{
    var connectionString = builder.Configuration.GetConnectionString("ApplyMate")
        ?? "Host=postgres;Port=5432;Database=applymate;Username=applymate;Password=local-dev-password";

    builder.Services.AddDbContext<AppDbContext>(o =>
    {
        o.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
        o.UseNpgsql(connectionString, npgsql =>
            npgsql.EnableRetryOnFailure(
                maxRetryCount: 5,
                maxRetryDelay: TimeSpan.FromSeconds(5),
                errorCodesToAdd: null));
    });
}

builder.Services.AddCors(options => options.AddPolicy("local-web",
    policy => policy.SetIsOriginAllowed(origin =>
    {
        // Resolve configurable origins when the CORS policy is evaluated. This keeps test-host
        // and environment-provided configuration aligned with the running application.
        var configuredExtensionId = builder.Configuration["APPLYMATE_EXTENSION_ID"]?.Trim();
        var allowedExtensionOrigin = configuredExtensionId is { Length: 32 } &&
            configuredExtensionId.All(c => c is >= 'a' and <= 'p')
                ? $"chrome-extension://{configuredExtensionId}"
                : null;
        var configuredWebOrigin = builder.Configuration["APPLYMATE_WEB_ORIGIN"]?.Trim();

        return origin.Equals("http://localhost:3000", StringComparison.OrdinalIgnoreCase) ||
               origin.Equals("http://127.0.0.1:3000", StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrWhiteSpace(configuredWebOrigin) &&
                origin.Equals(configuredWebOrigin, StringComparison.OrdinalIgnoreCase)) ||
               (allowedExtensionOrigin is not null &&
                origin.Equals(allowedExtensionOrigin, StringComparison.OrdinalIgnoreCase));
    })
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials()
        .WithExposedHeaders("X-Correlation-Id", "X-Api-Version", "X-Total-Count", "Content-Disposition")));

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseExceptionHandler();
app.UseCors("local-web");
app.UseAuthentication();
app.UseMiddleware<WorkspaceResolutionMiddleware>();
app.UseRateLimiter();
app.UseMiddleware<WorkspaceAuthMiddleware>();

app.MapOpenApi();
app.MapAuthEndpoints();
app.MapHealthAndSystemEndpoints();
app.MapProfileEndpoints();
app.MapResumeEndpoints();
app.MapJobEndpoints();
app.MapApplicationEndpoints();
app.MapAiEndpoints();
app.MapInterviewPrepEndpoints();
app.MapAnalyticsEndpoints();
app.MapDataManagementEndpoints();

app.Run();
return 0;

public partial class Program { }
