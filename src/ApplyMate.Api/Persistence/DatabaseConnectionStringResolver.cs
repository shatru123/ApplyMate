using Microsoft.Extensions.Configuration;
using Npgsql;

namespace ApplyMate.Api;

/// <summary>
/// Resolves the database connection from the standard PostgreSQL environment variables used by
/// managed platforms such as Render, while retaining explicit and Docker Compose configuration.
/// </summary>
public static class DatabaseConnectionStringResolver
{
    private const string ComposeFallback =
        "Host=postgres;Port=5432;Database=applymate;Username=applymate;Password=local-dev-password";

    public static string Resolve(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var configuredConnectionString = configuration.GetConnectionString("ApplyMate");
        if (!string.IsNullOrWhiteSpace(configuredConnectionString))
            return configuredConnectionString;

        var host = configuration["PGHOST"];
        if (string.IsNullOrWhiteSpace(host))
            return ComposeFallback;

        var database = configuration["PGDATABASE"];
        var username = configuration["PGUSER"];
        var password = configuration["PGPASSWORD"];

        if (string.IsNullOrWhiteSpace(database) ||
            string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "PGDATABASE, PGUSER, and PGPASSWORD are required when PGHOST is configured.");
        }

        var portValue = configuration["PGPORT"];
        var port = 5432;
        if (!string.IsNullOrWhiteSpace(portValue) &&
            (!int.TryParse(portValue, out port) || port is < 1 or > 65535))
        {
            throw new InvalidOperationException("PGPORT must be a valid TCP port between 1 and 65535.");
        }

        var connectionBuilder = new NpgsqlConnectionStringBuilder
        {
            Host = host.Trim(),
            Port = port,
            Database = database.Trim(),
            Username = username.Trim(),
            Password = password
        };

        return connectionBuilder.ConnectionString;
    }
}
