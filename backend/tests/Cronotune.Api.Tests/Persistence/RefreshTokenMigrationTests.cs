using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Abstractions;
using Cronotune.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Persistence;

public sealed class RefreshTokenMigrationTests : IAsyncLifetime
{
    private readonly TestDatabase _database = new() { ApplyMigrations = false };

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task Migration_ExpiresLegacySessionsWithoutDeletingTheAccount()
    {
        await using var context = _database.CreateDbContext();
        await context.GetService<IMigrator>().MigrateAsync("20261026150221_RenameDecksToCronotune");
        var user = new ApplicationUser { Id = Guid.NewGuid(), DisplayName = "Ada" };
        context.Users.Add(user);
        await context.SaveChangesAsync();
        var id = Guid.NewGuid();
        var revokedId = Guid.NewGuid();
        var expiresAt = DateTime.UtcNow.AddDays(7);
        var revokedAt = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO refresh_tokens (id, user_id, token_hash, expires_at, revoked_at)
            VALUES ({id}, {user.Id}, 'legacy-live', {expiresAt}, NULL),
                   ({revokedId}, {user.Id}, 'legacy-revoked', {expiresAt}, {revokedAt});
            """);

        await context.Database.MigrateAsync();

        var rows = await context.RefreshTokens.ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, token =>
        {
            Assert.Equal(token.Id, token.FamilyId);
            Assert.True(token.SessionStartedAt <= DateTime.UtcNow.AddDays(-30));
            Assert.NotNull(token.RevokedAt);
        });
        Assert.Equal(revokedAt, rows.Single(token => token.Id == revokedId).RevokedAt);
        await using var services = _database.CreateServices();
        await using var scope = services.CreateAsyncScope();
        Assert.Equal(2, await scope.ServiceProvider.GetRequiredService<IRefreshTokenStore>().PruneAsync());
        Assert.Empty(await context.RefreshTokens.ToListAsync());
        Assert.Equal("Ada", (await context.Users.SingleAsync()).DisplayName);
    }
}
