using Npgsql;
using Xunit;

namespace ApplyMate.Api.Tests;

public sealed class PostgresDiscoveryLeaderLeaseTests
{
    [Fact]
    public async Task Advisory_lease_is_exclusive_and_is_released_when_the_session_closes()
    {
        var configuredConnection = Environment.GetEnvironmentVariable("APPLYMATE_TEST_POSTGRES_CONNECTION");
        if (string.IsNullOrWhiteSpace(configuredConnection))
            return; // The dedicated Compose CI job supplies PostgreSQL for this integration test.

        var connectionString = new NpgsqlConnectionStringBuilder(configuredConnection)
        {
            Pooling = false
        }.ConnectionString;

        await using var first = new NpgsqlConnection(connectionString);
        await using var second = new NpgsqlConnection(connectionString);
        await using var third = new NpgsqlConnection(connectionString);

        await first.OpenAsync();
        await second.OpenAsync();
        await third.OpenAsync();

        Assert.True(await PostgresDiscoveryLeaderLease.TryAcquireAsync(first, CancellationToken.None));
        Assert.False(await PostgresDiscoveryLeaderLease.TryAcquireAsync(second, CancellationToken.None));

        Assert.True(await PostgresDiscoveryLeaderLease.ReleaseAsync(first, CancellationToken.None));
        Assert.True(await PostgresDiscoveryLeaderLease.TryAcquireAsync(second, CancellationToken.None));

        // A crashed/stopped scheduler releases a session-level advisory lock when its
        // database connection closes, allowing another API replica to become leader.
        await second.CloseAsync();
        Assert.True(await PostgresDiscoveryLeaderLease.TryAcquireAsync(third, CancellationToken.None));
        Assert.True(await PostgresDiscoveryLeaderLease.ReleaseAsync(third, CancellationToken.None));
    }
}
