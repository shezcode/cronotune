using Cronotune.Infrastructure;
using Cronotune.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Cronotune.Api.Tests.TestInfrastructure;

// Creates a throwaway database on the Postgres server named by ConnectionStrings__Default and drops it
// afterwards. The dev container has no Docker daemon by design, so this stands in for Testcontainers; CI
// points the same variable at a Postgres service container. The configured database itself is never used.
public sealed class TestDatabase : IAsyncLifetime
{
    private const string ServerEnvironmentVariable = "ConnectionStrings__Default";

    private readonly string _name = $"cronotune_test_{Guid.NewGuid():N}";
    private string _maintenanceConnectionString = string.Empty;

    public string ConnectionString { get; private set; } = string.Empty;

    // False leaves the database empty, for tests of what applies the migrations.
    public bool ApplyMigrations { get; init; } = true;

    public async Task InitializeAsync()
    {
        var server = Environment.GetEnvironmentVariable(ServerEnvironmentVariable)
            ?? throw new InvalidOperationException(
                $"Set {ServerEnvironmentVariable} to a Postgres server where the tests may create and drop databases.");

        var builder = new NpgsqlConnectionStringBuilder(server) { Database = "postgres" };
        _maintenanceConnectionString = builder.ConnectionString;

        await ExecuteOnServerAsync($"CREATE DATABASE \"{_name}\"");

        builder.Database = _name;
        ConnectionString = builder.ConnectionString;

        if (!ApplyMigrations)
        {
            return;
        }

        await using var context = CreateDbContext();
        await context.Database.MigrateAsync();
    }

    // Built through AddCronotuneInfrastructure so tests exercise the real registration (Npgsql, snake_case).
    public ServiceProvider CreateServices() =>
        new ServiceCollection()
            .AddCronotuneInfrastructure(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = ConnectionString })
                .Build())
            .BuildServiceProvider();

    // A fresh, untracked context per call, so reads in tests hit the database rather than the change tracker.
    public CronotuneDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<CronotuneDbContext>();
        options.UseCronotuneDatabase(ConnectionString);
        return new CronotuneDbContext(options.Options);
    }

    public async Task DisposeAsync()
    {
        if (_maintenanceConnectionString.Length == 0)
        {
            return; // InitializeAsync never reached the server, so there is nothing to drop
        }

        // Only this database's pool: clearing every pool would throw away other fixtures' warm connections.
        if (ConnectionString.Length > 0)
        {
            using var ownConnection = new NpgsqlConnection(ConnectionString);
            NpgsqlConnection.ClearPool(ownConnection);
        }

        await ExecuteOnServerAsync($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)");
    }

    // _name is built only from a GUID, so interpolating it into DDL (which can't take parameters) is safe.
    private async Task ExecuteOnServerAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_maintenanceConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
