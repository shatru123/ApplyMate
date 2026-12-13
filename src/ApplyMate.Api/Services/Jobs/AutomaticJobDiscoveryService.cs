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
                    await RunAllWorkspacesAsync(stoppingToken);

                await Task.Delay(interval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown.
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
