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
    // A session-level PostgreSQL advisory lock elects one scheduler leader across
    // all API replicas. The leader holds the lock for its lifetime; a dead process
    // or broken DB session releases it so another replica can take over.
    private const long DiscoveryLeaderLockKey = 0x4150504C594D4154L;
    private static readonly TimeSpan LeaderHeartbeatInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FollowerElectionInterval = TimeSpan.FromSeconds(15);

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
                if (!readiness.IsReady)
                {
                    await Task.Delay(FollowerElectionInterval, stoppingToken);
                    continue;
                }

                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var providerName = db.Database.ProviderName ?? "";

                if (!providerName.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
                {
                    // Tests and non-PostgreSQL development adapters do not provide
                    // cross-process coordination. Production is configured for Npgsql.
                    logger.LogWarning(
                        "Scheduled discovery is running without leader election because provider {Provider} does not support PostgreSQL advisory locks.",
                        providerName);
                    await RunAllWorkspacesAsync(stoppingToken);
                    await Task.Delay(interval, stoppingToken);
                    continue;
                }

                var lockAcquired = false;
                var connectionOpened = false;
                try
                {
                    await db.Database.OpenConnectionAsync(stoppingToken);
                    connectionOpened = true;
                    lockAcquired = await TryAcquireLeaderLockAsync(db, stoppingToken);

                    if (!lockAcquired)
                    {
                        logger.LogDebug(
                            "Another API replica owns the scheduled discovery leader lock; this replica will retry election.");
                        await db.Database.CloseConnectionAsync();
                        connectionOpened = false;
                        await Task.Delay(FollowerElectionInterval, stoppingToken);
                        continue;
                    }

                    logger.LogInformation("This API replica was elected scheduled discovery leader.");
                    var nextRunAt = DateTimeOffset.UtcNow;

                    while (!stoppingToken.IsCancellationRequested)
                    {
                        // Verify the lock-owning session is still alive. If PostgreSQL
                        // restarts or the connection breaks, stop acting as leader and re-elect.
                        await VerifyLeaderConnectionAsync(db, stoppingToken);

                        if (readiness.IsReady && DateTimeOffset.UtcNow >= nextRunAt)
                        {
                            await RunAllWorkspacesWithLeaseHeartbeatAsync(db, stoppingToken);
                            nextRunAt = DateTimeOffset.UtcNow.Add(interval);
                        }

                        await Task.Delay(LeaderHeartbeatInterval, stoppingToken);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Scheduled discovery leader lost its database lease or failed; another election will be attempted.");
                }
                finally
                {
                    if (connectionOpened)
                    {
                        if (lockAcquired)
                            await ReleaseLeaderLockAsync(db);

                        await db.Database.CloseConnectionAsync();
                    }
                }

                if (!stoppingToken.IsCancellationRequested)
                    await Task.Delay(FollowerElectionInterval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown. Disposing the lease scope closes the owning session
            // and PostgreSQL automatically releases its session-level advisory lock.
        }
    }

    private static async Task<bool> TryAcquireLeaderLockAsync(AppDbContext db, CancellationToken ct)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT pg_try_advisory_lock(@lockKey);";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "lockKey";
        parameter.Value = DiscoveryLeaderLockKey;
        command.Parameters.Add(parameter);

        return await command.ExecuteScalarAsync(ct) is true;
    }

    private static async Task VerifyLeaderConnectionAsync(AppDbContext db, CancellationToken ct)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT 1;";
        await command.ExecuteScalarAsync(ct);
    }

    private async Task ReleaseLeaderLockAsync(AppDbContext db)
    {
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = "SELECT pg_advisory_unlock(@lockKey);";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "lockKey";
            parameter.Value = DiscoveryLeaderLockKey;
            command.Parameters.Add(parameter);

            var released = await command.ExecuteScalarAsync(CancellationToken.None);
            if (released is not true)
                logger.LogError("PostgreSQL reported that the scheduled discovery leader lock was not held by this session.");
        }
        catch (Exception ex)
        {
            // Closing the connection afterwards also releases a session-level advisory lock.
            logger.LogError(ex, "Unable to explicitly release the scheduled discovery leader lock.");
        }
    }

    private async Task RunAllWorkspacesWithLeaseHeartbeatAsync(AppDbContext leaseDb, CancellationToken ct)
    {
        using var cycleCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var runTask = RunAllWorkspacesAsync(cycleCancellation.Token);

        try
        {
            while (!runTask.IsCompleted)
            {
                var heartbeat = Task.Delay(LeaderHeartbeatInterval, ct);
                var completed = await Task.WhenAny(runTask, heartbeat);
                if (completed == runTask)
                    break;

                await VerifyLeaderConnectionAsync(leaseDb, ct);
            }

            await runTask;
        }
        catch
        {
            // If the lease connection fails, stop the active workspace cycle before
            // releasing the lock so a replacement leader cannot overlap this replica.
            cycleCancellation.Cancel();
            try { await runTask; }
            catch { /* Observe the canceled/failed cycle; preserve the lease failure. */ }
            throw;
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
