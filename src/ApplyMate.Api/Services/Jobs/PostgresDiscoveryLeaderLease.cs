using System.Data.Common;

namespace ApplyMate.Api;

/// <summary>
/// Coordinates the scheduled discovery worker across API replicas sharing PostgreSQL.
/// The lock is session-scoped and is released when its owning connection closes.
/// </summary>
public static class PostgresDiscoveryLeaderLease
{
    // A stable, application-specific 64-bit advisory-lock key ("APPLYMAT").
    public const long LockKey = 0x4150504C594D4154L;

    public static async Task<bool> TryAcquireAsync(DbConnection openConnection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(openConnection);
        if (openConnection.State != System.Data.ConnectionState.Open)
            throw new InvalidOperationException("The PostgreSQL lease connection must be open.");

        await using var command = openConnection.CreateCommand();
        command.CommandText = "SELECT pg_try_advisory_lock(@lockKey);";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "lockKey";
        parameter.Value = LockKey;
        command.Parameters.Add(parameter);

        return await command.ExecuteScalarAsync(ct) is true;
    }

    public static async Task<bool> ReleaseAsync(DbConnection openConnection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(openConnection);
        if (openConnection.State != System.Data.ConnectionState.Open)
            return false;

        await using var command = openConnection.CreateCommand();
        command.CommandText = "SELECT pg_advisory_unlock(@lockKey);";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "lockKey";
        parameter.Value = LockKey;
        command.Parameters.Add(parameter);

        return await command.ExecuteScalarAsync(ct) is true;
    }
}
