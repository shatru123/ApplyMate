using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed class DatabaseReadinessState
{
    private readonly object _gate = new();
    private string _status = "Pending";
    private string? _lastError;
    private int _attempts;
    private DateTime? _lastAttemptUtc;
    private DateTime? _readyAtUtc;

    public bool IsReady
    {
        get { lock (_gate) return _status == "Ready"; }
    }

    public object GetSnapshot()
    {
        lock (_gate)
        {
            return new
            {
                status = _status,
                attempts = _attempts,
                lastAttemptUtc = _lastAttemptUtc,
                readyAtUtc = _readyAtUtc,
                lastError = _lastError
            };
        }
    }

    public void RecordAttempt()
    {
        lock (_gate)
        {
            _attempts++;
            _lastAttemptUtc = DateTime.UtcNow;
        }
    }

    public void MarkReady()
    {
        lock (_gate)
        {
            _status = "Ready";
            _lastError = null;
            _readyAtUtc = DateTime.UtcNow;
        }
    }

    public void MarkDegraded(string error)
    {
        lock (_gate)
        {
            _status = "Unavailable";
            _lastError = error;
        }
    }
}

public sealed class DatabaseStartupService(
    IServiceProvider services,
    DatabaseReadinessState readiness,
    ILogger<DatabaseStartupService> logger) : BackgroundService
{
    private const string InitialMigrationId = "20261212150803_InitialMvpSchema";
    private const string ProductVersion = "10.0.16";

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        // Perform one immediate attempt during host startup so healthy databases are migrated before accepting traffic.
        var ok = await TryInitializeOnceAsync(cancellationToken);
        if (ok) return;

        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delaySeconds = 2;
        while (!stoppingToken.IsCancellationRequested && !readiness.IsReady)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            if (await TryInitializeOnceAsync(stoppingToken))
                break;

            delaySeconds = Math.Min(delaySeconds * 2, 30);
        }
    }

    public async Task<bool> TryInitializeOnceAsync(CancellationToken cancellationToken)
    {
        readiness.RecordAttempt();
        try
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            if (!db.Database.IsRelational())
            {
                await db.Database.EnsureCreatedAsync(cancellationToken);
            }
            else
            {
                await EnsureLegacyEnsureCreatedBaselinedAsync(db, cancellationToken);
                await db.Database.MigrateAsync(cancellationToken);
            }

            await WorkspaceSchemaInitializer.EnsureAsync(db, cancellationToken);
            await SeedDefaultsAsync(db, cancellationToken);
            readiness.MarkReady();
            logger.LogInformation("Database initialization and migrations completed successfully.");
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var safeMessage = $"{ex.GetType().Name}: {ex.Message}";
            readiness.MarkDegraded(safeMessage);
            logger.LogWarning("Database is not yet ready ({Error}). Will continue retrying in background.", safeMessage);
            return false;
        }
    }

    private static async Task EnsureLegacyEnsureCreatedBaselinedAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        // Preserve data on existing MVP databases originally provisioned via EnsureCreatedAsync().
        if (db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) != true)
            return;

        var conn = db.Database.GetDbConnection();
        var shouldClose = conn.State != System.Data.ConnectionState.Open;
        if (shouldClose) await conn.OpenAsync(cancellationToken);
        try
        {
            static async Task<bool> TableExistsAsync(DbConnection connection, string tableName, CancellationToken ct)
            {
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = $"SELECT to_regclass('public.\"{tableName}\"') IS NOT NULL;";
                var scalar = await cmd.ExecuteScalarAsync(ct);
                return scalar is bool b && b;
            }

            var hasHistory = await TableExistsAsync(conn, "__EFMigrationsHistory", cancellationToken);
            if (hasHistory) return;

            var hasLegacyProfile = await TableExistsAsync(conn, "CandidateProfiles", cancellationToken);
            if (!hasLegacyProfile) return;

            await using var createHistory = conn.CreateCommand();
            createHistory.CommandText = """
                CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
                    "MigrationId" character varying(150) NOT NULL,
                    "ProductVersion" character varying(32) NOT NULL,
                    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
                );
                INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
                VALUES (@id, @ver)
                ON CONFLICT ("MigrationId") DO NOTHING;
                """;
            var p1 = createHistory.CreateParameter();
            p1.ParameterName = "@id";
            p1.Value = InitialMigrationId;
            createHistory.Parameters.Add(p1);

            var p2 = createHistory.CreateParameter();
            p2.ParameterName = "@ver";
            p2.Value = ProductVersion;
            createHistory.Parameters.Add(p2);

            await createHistory.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            if (shouldClose) await conn.CloseAsync();
        }
    }

    public static Task SeedDefaultsAsync(AppDbContext db, CancellationToken cancellationToken) =>
        SeedWorkspaceDefaultsAsync(db, WorkspaceContext.LocalWorkspaceId, cancellationToken);

    public static async Task SeedWorkspaceDefaultsAsync(AppDbContext db, Guid workspaceId, CancellationToken cancellationToken)
    {
        if (!await db.Workspaces.AnyAsync(x => x.Id == workspaceId, cancellationToken))
        {
            db.Workspaces.Add(new Workspace
            {
                Id = workspaceId,
                Name = workspaceId == WorkspaceContext.LocalWorkspaceId ? "Local Workspace" : "Candidate Workspace",
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        if (!await db.CandidateProfiles.IgnoreQueryFilters().AnyAsync(x => x.WorkspaceId == workspaceId && x.Id == 1, cancellationToken))
        {
            db.CandidateProfiles.Add(new CandidateProfile { Id = 1, WorkspaceId = workspaceId, UpdatedAtUtc = DateTime.UtcNow });
        }

        if (!await db.WorkspaceSettings.IgnoreQueryFilters().AnyAsync(x => x.WorkspaceId == workspaceId && x.Id == 1, cancellationToken))
        {
            db.WorkspaceSettings.Add(new WorkspaceSettings
            {
                Id = 1,
                WorkspaceId = workspaceId,
                AllowedStageTransitionsJson = System.Text.Json.JsonSerializer.Serialize(ApplicationStages.DefaultTransitions),
                UpdatedAtUtc = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
