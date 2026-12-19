using ApplyMate.Api;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace ApplyMate.Api.Tests;

public sealed class DatabaseConnectionStringResolverTests
{
    [Fact]
    public void Resolve_PrefersExplicitApplyMateConnectionString()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["ConnectionStrings:ApplyMate"] = "Host=explicit-db;Port=5433;Database=explicit;Username=explicit-user;Password=secret"
        });

        var result = DatabaseConnectionStringResolver.Resolve(configuration);

        var parsed = new NpgsqlConnectionStringBuilder(result);
        Assert.Equal("explicit-db", parsed.Host);
        Assert.Equal(5433, parsed.Port);
        Assert.Equal("explicit", parsed.Database);
    }

    [Fact]
    public void Resolve_BuildsNpgsqlConnectionStringFromPostgresEnvironmentVariables()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["PGHOST"] = "private-db.internal",
            ["PGPORT"] = "5432",
            ["PGDATABASE"] = "applymate",
            ["PGUSER"] = "applymate-user",
            ["PGPASSWORD"] = "p;ass word"
        });

        var result = DatabaseConnectionStringResolver.Resolve(configuration);

        var parsed = new NpgsqlConnectionStringBuilder(result);
        Assert.Equal("private-db.internal", parsed.Host);
        Assert.Equal(5432, parsed.Port);
        Assert.Equal("applymate", parsed.Database);
        Assert.Equal("applymate-user", parsed.Username);
        Assert.Equal("p;ass word", parsed.Password);
    }

    [Fact]
    public void Resolve_UsesComposeFallbackWhenNoConnectionSettingsExist()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>());

        var result = DatabaseConnectionStringResolver.Resolve(configuration);

        var parsed = new NpgsqlConnectionStringBuilder(result);
        Assert.Equal("postgres", parsed.Host);
        Assert.Equal("applymate", parsed.Database);
        Assert.Equal("applymate", parsed.Username);
    }

    [Fact]
    public void Resolve_RejectsIncompleteManagedPostgresConfiguration()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["PGHOST"] = "private-db.internal",
            ["PGDATABASE"] = "applymate",
            ["PGUSER"] = "applymate-user"
        });

        var exception = Assert.Throws<InvalidOperationException>(
            () => DatabaseConnectionStringResolver.Resolve(configuration));

        Assert.Contains("PGPASSWORD", exception.Message);
    }

    private static IConfiguration BuildConfiguration(IDictionary<string, string?> values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
}
