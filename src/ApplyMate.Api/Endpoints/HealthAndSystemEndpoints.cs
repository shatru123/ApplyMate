namespace ApplyMate.Api;

public static class HealthAndSystemEndpoints
{
    public static IEndpointRouteBuilder MapHealthAndSystemEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", async (
            AppDbContext db,
            DatabaseReadinessState readiness,
            GeminiApiClient gemini,
            CancellationToken ct) =>
        {
            var canConnect = await SafeCanConnectAsync(db, ct);
            if (!canConnect)
            {
                return Results.Json(new
                {
                    status = "unhealthy",
                    database = "unavailable",
                    service = "ApplyMate.Api",
                    readiness = readiness.GetSnapshot()
                }, statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            return Results.Ok(new
            {
                status = "healthy",
                database = "connected",
                service = "ApplyMate.Api",
                geminiConfigured = gemini.IsConfigured,
                readiness = readiness.GetSnapshot()
            });
        });

        app.MapGet("/health/live", () =>
            Results.Ok(new
            {
                status = "alive",
                service = "ApplyMate.Api",
                timestampUtc = DateTime.UtcNow
            }));

        app.MapGet("/health/ready", async (
            AppDbContext db,
            DatabaseReadinessState readiness,
            CancellationToken ct) =>
        {
            var canConnect = await SafeCanConnectAsync(db, ct);
            if (readiness.IsReady && canConnect)
            {
                return Results.Ok(new
                {
                    status = "ready",
                    database = "connected",
                    readiness = readiness.GetSnapshot()
                });
            }

            return Results.Json(new
            {
                status = "not_ready",
                database = canConnect ? "connected" : "unavailable",
                readiness = readiness.GetSnapshot()
            }, statusCode: StatusCodes.Status503ServiceUnavailable);
        });

        app.MapGet("/api/v1/system/security", (
            IConfiguration configuration,
            IHostEnvironment environment,
            GeminiApiClient gemini) =>
        {
            var authKeyEnabled = !string.IsNullOrWhiteSpace(WorkspaceAuthMiddleware.GetConfiguredWorkspaceKey(configuration));
            var authenticationRequired = configuration.GetValue<bool?>("Security:RequireAuthentication")
                ?? (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"));
            var configuredExtensionId = configuration["APPLYMATE_EXTENSION_ID"]?.Trim();
            var configuredWebOrigin = configuration["APPLYMATE_WEB_ORIGIN"]?.Trim();
            var autoDiscoveryEnabled = configuration.GetValue<bool?>("JOB_DISCOVERY_ENABLED")
                ?? !environment.IsEnvironment("Testing");
            var intervalMinutes = Math.Clamp(configuration.GetValue<int?>("JOB_DISCOVERY_INTERVAL_MINUTES") ?? 360, 15, 1440);
            var adzunaConfigured = !string.IsNullOrWhiteSpace(configuration["ADZUNA_APP_ID"]) &&
                                   !string.IsNullOrWhiteSpace(configuration["ADZUNA_APP_KEY"]);
            var joobleConfigured = !string.IsNullOrWhiteSpace(configuration["JOOBLE_API_KEY"]);

            var origins = new List<string>
            {
                "http://localhost:3000",
                "http://127.0.0.1:3000"
            };
            if (!string.IsNullOrWhiteSpace(configuredWebOrigin) &&
                !origins.Contains(configuredWebOrigin, StringComparer.OrdinalIgnoreCase))
            {
                origins.Add(configuredWebOrigin);
            }
            if (!string.IsNullOrWhiteSpace(configuredExtensionId))
                origins.Add($"chrome-extension://{configuredExtensionId}");

            return Results.Ok(new
            {
                localOnlyMode = true,
                environment = environment.EnvironmentName,
                authenticationRequired,
                workspaceAuthEnabled = authKeyEnabled || authenticationRequired,
                extensionCorsConfigured = !string.IsNullOrWhiteSpace(configuredExtensionId),
                configuredWebOrigin = string.IsNullOrWhiteSpace(configuredWebOrigin) ? null : configuredWebOrigin,
                authHeaderName = "X-ApplyMate-Key",
                gemini = gemini.GetHealthConfigurationSnapshot(),
                jobDiscovery = new
                {
                    automaticEnabled = autoDiscoveryEnabled,
                    intervalMinutes,
                    adzunaConfigured,
                    joobleConfigured
                },
                corsAllowedOrigins = origins,
                securityHeaders = new[]
                {
                    "X-Content-Type-Options: nosniff",
                    "X-Frame-Options: DENY",
                    "Referrer-Policy: no-referrer",
                    "X-Permitted-Cross-Domain-Policies: none",
                    "Cache-Control: no-store"
                }
            });
        });

        return app;
    }

    private static async Task<bool> SafeCanConnectAsync(AppDbContext db, CancellationToken ct)
    {
        try
        {
            return await db.Database.CanConnectAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }
}
