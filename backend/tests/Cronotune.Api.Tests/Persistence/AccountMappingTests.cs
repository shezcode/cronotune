using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Persistence;

public class AccountMappingTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task UserCreatedThroughUserManager_PersistsItsDisplayNameInTheUsersTable()
    {
        await using var services = database.CreateServices();
        var userId = await CreateUserAsync(services, "ana@example.com", "Ana Beat");

        await using (var scope = services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var stored = await userManager.FindByEmailAsync("ana@example.com");
            Assert.Equal("Ana Beat", stored?.DisplayName);
        }

        await using var context = database.CreateDbContext();
        var displayName = await context.Database
            .SqlQuery<string>($"SELECT display_name AS \"Value\" FROM users WHERE id = {userId}")
            .SingleAsync();
        Assert.Equal("Ana Beat", displayName);
    }

    [Fact]
    public async Task UserStatsAndRefreshTokens_RoundTripForAUser()
    {
        await using var services = database.CreateServices();
        var userId = await CreateUserAsync(services, "bo@example.com", "Bo Tempo");
        var expiresAt = new DateTime(2026, 9, 22, 12, 0, 0, DateTimeKind.Utc);

        await using (var context = database.CreateDbContext())
        {
            context.UserStats.Add(new UserStats
            {
                UserId = userId, GamesPlayed = 4, GamesWon = 1, CardsPlaced = 30, CardsCorrect = 21, TokensEarned = 6,
            });
            var tokenId = Guid.NewGuid();
            context.RefreshTokens.Add(new RefreshToken
            {
                Id = tokenId, UserId = userId, FamilyId = tokenId, SessionStartedAt = expiresAt.AddDays(-7),
                TokenHash = "hash-bo", ExpiresAt = expiresAt,
            });
            await context.SaveChangesAsync();
        }

        await using (var context = database.CreateDbContext())
        {
            var stats = await context.UserStats.SingleAsync(s => s.UserId == userId);
            Assert.Equal((4, 1, 30, 21, 6), (stats.GamesPlayed, stats.GamesWon, stats.CardsPlaced, stats.CardsCorrect, stats.TokensEarned));

            var token = await context.RefreshTokens.SingleAsync(t => t.UserId == userId);
            Assert.NotEqual(Guid.Empty, token.Id);
            Assert.Equal(token.Id, token.FamilyId);
            Assert.Equal(expiresAt.AddDays(-7), token.SessionStartedAt);
            Assert.Equal("hash-bo", token.TokenHash);
            Assert.Equal(expiresAt, token.ExpiresAt);
            Assert.Null(token.RevokedAt);
        }
    }

    [Fact]
    public async Task RefreshTokenHash_IsUnique()
    {
        await using var services = database.CreateServices();
        var userId = await CreateUserAsync(services, "cy@example.com", "Cy Chord");
        var expiresAt = DateTime.UtcNow.AddDays(7);

        await using var context = database.CreateDbContext();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        context.RefreshTokens.Add(new RefreshToken
        {
            Id = firstId, UserId = userId, FamilyId = firstId, SessionStartedAt = expiresAt.AddDays(-7),
            TokenHash = "same-hash", ExpiresAt = expiresAt,
        });
        context.RefreshTokens.Add(new RefreshToken
        {
            Id = secondId, UserId = userId, FamilyId = secondId, SessionStartedAt = expiresAt.AddDays(-7),
            TokenHash = "same-hash", ExpiresAt = expiresAt,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    private static async Task<Guid> CreateUserAsync(ServiceProvider services, string email, string displayName)
    {
        await using var scope = services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, DisplayName = displayName };

        var result = await userManager.CreateAsync(user, "Str0ng!Passw0rd");
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(error => error.Description)));

        return user.Id;
    }
}
