using Cronotune.Api.Tests.Auth;
using Cronotune.Api.Tests.TestInfrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace Cronotune.Api.Tests.Deployment;

// The production stack has no other step that migrates its database (docker-compose.prod.yml), so the API applies
// pending migrations before serving when Database:MigrateOnStartup is set.
public sealed class MigrateOnStartupTests : IAsyncLifetime
{
    private readonly TestDatabase _database = new() { ApplyMigrations = false };

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync() => _database.DisposeAsync();

    private void StartApi(bool migrateOnStartup)
    {
        using var factory = new AuthApiFactory { ConnectionString = _database.ConnectionString, DisableBackgroundServices = true }
            .WithWebHostBuilder(builder => builder.UseSetting("Database:MigrateOnStartup", migrateOnStartup.ToString()));
        factory.CreateClient();
    }

    [Fact]
    public async Task WhenEnabled_AnEmptyDatabaseIsMigratedBeforeTheHostServes()
    {
        StartApi(migrateOnStartup: true);

        await using var context = _database.CreateDbContext();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.NotEmpty(await context.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task WhenNotSet_TheDatabaseIsLeftAlone()
    {
        StartApi(migrateOnStartup: false);

        await using var context = _database.CreateDbContext();
        Assert.Empty(await context.Database.GetAppliedMigrationsAsync());
    }
}
