using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

/// <summary>
/// Periodically refreshes every candidate workspace independently. The interval and
/// provider credentials are deployment configuration; no candidate profile data is logged.
/// </summary>
public sealed class AutomaticJobDiscoveryService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IHostEnvironment environment,
    DatabaseReadinessState readiness,
    ILogger<AutomaticJobDiscoveryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var enabled = configuration.GetValue<bool?>("JOB_DISCOVERY_ENABLED")
            ?? !environment.IsEnvironment("Testing");
        if (!enabled)
        {
            logger.LogInformation("Automatic job discovery is disabled.");
            return;
        }

        var configuredMinutes = configuration.GetValue<int?>("JOB_DISCOVERY_INTERVAL_MINUTES") ?? 360;
        var interval = TimeSpan.FromMinutes(Math.Clamp(configuredMinutes, 15, 1440));

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                if (readiness.IsReady)
                    await RunScheduledDiscoveryWithLeaseAsync(stoppingToken);

                await Task.Delay(interval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown.
        }
    }

    // One PostgreSQL session-level advisory lock coordinates every API replica.
    // The lock is released automatically if the owning process or DB connection dies.
    private const long DiscoveryLeaseLockKey = 0x4150504C594D4154L;

    private async Task RunScheduledDiscoveryWithLeaseAsync(CancellationToken ct)
    {
        await using var leaseScope = scopeFactory.CreateAsyncScope();
        var db = leaseScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var providerName = db.Database.ProviderName ?? "";

        // Production uses PostgreSQL. Keep a safe local fallback for non-PostgreSQL
        // hosts used by tests or development adapters, and make the limitation visible.
        if (!providerName.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning(
                "Scheduled discovery is running without a distributed database lease because provider {Provider} does not support PostgreSQL advisory locks.",
                providerName);
            await RunAllWorkspacesAsync(ct);
            return;
        }

        await db.Database.OpenConnectionAsync(ct);
        var lockAcquired = false;
        try
        {
            await using (var acquire = db.Database.GetDbConnection().CreateCommand())
            {
                acquire.CommandText = "SELECT pg_try_advisory_lock(@lockKey);";
                var parameter = acquire.CreateParameter();
                parameter.ParameterName = "lockKey";
                parameter.Value = DiscoveryLeaseLockKey;
                acquire.Parameters.Add(parameter);

                var result = await acquire.ExecuteScalarAsync(ct);
                lockAcquired = result is true;
            }

            if (!lockAcquired)
            {
                logger.LogInformation(
                    "Scheduled discovery skipped on this API replica because another replica owns the PostgreSQL discovery lease.");
                return;
            }

            logger.LogDebug("Scheduled discovery lease acquired for this API replica.");
            await RunAllWorkspacesAsync(ct);
        }
        finally
        {
            try
            {
                if (lockAcquired)
                {
                    await using var release = db.Database.GetDbConnection().CreateCommand();
                    release.CommandText = "SELECT pg_advisory_unlock(@lockKey);";
                    var parameter = release.CreateParameter();
                    parameter.ParameterName = "lockKey";
                    parameter.Value = DiscoveryLeaseLockKey;
                    release.Parameters.Add(parameter);

                    var released = await release.ExecuteScalarAsync(CancellationToken.None);
                    if (released is not true)
                    {
                        logger.LogError(
                            "PostgreSQL reported that the scheduled discovery lease was not held by the releasing session.");
                    }
                }
            }
            catch (Exception ex)
            {
                // Closing the connection below also releases a session-level advisory lock.
                logger.LogError(ex, "Unable to explicitly release the PostgreSQL scheduled discovery lease.");
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }

    private async Task RunAllWorkspacesAsync(CancellationToken ct)
    {
        List<Guid> workspaceIds;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            workspaceIds = await db.Workspaces.AsNoTracking()
                .OrderBy(x => x.CreatedAtUtc)
                .Select(x => x.Id)
                .ToListAsync(ct);
        }

        var hasAdzuna = !string.IsNullOrWhiteSpace(configuration["ADZUNA_APP_ID"]) &&
                        !string.IsNullOrWhiteSpace(configuration["ADZUNA_APP_KEY"]);
        var hasJooble = !string.IsNullOrWhiteSpace(configuration["JOOBLE_API_KEY"]);

        foreach (var workspaceId in workspaceIds)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var workspace = scope.ServiceProvider.GetRequiredService<WorkspaceContext>();
                workspace.UseWorkspace(workspaceId);

                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var profile = await db.CandidateProfiles.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == 1, ct);
                if (profile is null) continue;

                var hasCandidateTerms =
                    (profile.Skills?.Count ?? 0) > 0 ||
                    (profile.PreferredJobTitles?.Count ?? 0) > 0 ||
                    !string.IsNullOrWhiteSpace(profile.Headline);

                var hasEnabledBoards = await db.JobSources.AsNoTracking().AnyAsync(x => x.Enabled, ct);
                var runAdzuna = hasAdzuna && hasCandidateTerms;
                var runJooble = hasJooble && hasCandidateTerms;
                if (!hasEnabledBoards && !runAdzuna && !runJooble)
                    continue;

                var location = profile.Locations?
                    .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x) &&
                                         !x.Equals("remote", StringComparison.OrdinalIgnoreCase))
                    ?? "India";

                var discovery = scope.ServiceProvider.GetRequiredService<JobDiscoveryService>();
                var result = await discovery.RunDiscoveryAndPersistAsync(new JobDiscoveryRequest(
                    GreenhouseBoards: [],
                    LeverBoards: [],
                    UseSavedSources: true,
                    Location: location,
                    IncludeAdzuna: runAdzuna,
                    IncludeJooble: runJooble), ct);

                logger.LogInformation(
                    "Scheduled discovery completed for workspace {WorkspaceId}: status={Status}, added={Added}, updated={Updated}, sources={Sources}.",
                    workspaceId, result.Run.Status, result.Added, result.Updated, result.Reports.Count);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Scheduled job discovery failed for workspace {WorkspaceId}.", workspaceId);
            }
        }
    }
}
