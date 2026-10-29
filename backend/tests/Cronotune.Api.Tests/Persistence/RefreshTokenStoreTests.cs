using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Abstractions;
using Cronotune.Infrastructure;
using Cronotune.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Persistence;

public sealed class RefreshTokenStoreTests : IClassFixture<TestDatabase>, IDisposable
{
    private readonly TestDatabase _database;
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly ServiceProvider _services;

    public RefreshTokenStoreTests(TestDatabase database)
    {
        _database = database;
        _services = new ServiceCollection()
            .AddSingleton<TimeProvider>(_time)
            .AddCronotuneInfrastructure(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = database.ConnectionString })
                .Build())
            .BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task Reuse_RevokesDescendantsButNotOtherLoginFamilies()
    {
        var userId = await CreateUserAsync();
        var original = await IssueAsync(userId);
        var otherLogin = await IssueAsync(userId);
        var otherUserLogin = await IssueAsync(await CreateUserAsync());
        var replacement = Assert.IsType<RefreshTokenRotation>(await RotateAsync(original));
        var descendant = Assert.IsType<RefreshTokenRotation>(await RotateAsync(replacement.RefreshToken));

        Assert.Null(await RotateAsync(original));

        Assert.Null(await RotateAsync(descendant.RefreshToken));
        Assert.NotNull(await RotateAsync(otherLogin));
        Assert.NotNull(await RotateAsync(otherUserLogin));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Logout_RevokesOnlyItsFamilyEvenWithAnOlderToken(bool useOlderToken)
    {
        var userId = await CreateUserAsync();
        var original = await IssueAsync(userId);
        var otherLogin = await IssueAsync(userId);
        var replacement = Assert.IsType<RefreshTokenRotation>(await RotateAsync(original));
        await using var scope = _services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IRefreshTokenStore>();

        await store.RevokeAsync(useOlderToken ? original : replacement.RefreshToken);

        Assert.Null(await RotateAsync(replacement.RefreshToken));
        Assert.NotNull(await RotateAsync(otherLogin));
    }

    [Fact]
    public async Task ConcurrentReplayAndRotation_LeaveNoUsableDescendant()
    {
        var original = await IssueAsync(await CreateUserAsync());
        var replacement = Assert.IsType<RefreshTokenRotation>(await RotateAsync(original));

        var rotations = await Task.WhenAll(RotateAsync(original), RotateAsync(replacement.RefreshToken));

        Assert.Null(rotations[0]);
        if (rotations[1] is { } descendant)
            Assert.Null(await RotateAsync(descendant.RefreshToken));
        Assert.Null(await RotateAsync(replacement.RefreshToken));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public async Task Rotation_StopsAtThirtyDaysFromLogin(int secondsFromCap, bool succeeds)
    {
        var token = await IssueAsync(await CreateUserAsync());
        for (var day = 6; day <= 24; day += 6)
        {
            _time.Advance(TimeSpan.FromDays(6));
            token = Assert.IsType<RefreshTokenRotation>(await RotateAsync(token)).RefreshToken;
        }
        _time.Advance(TimeSpan.FromDays(6) + TimeSpan.FromSeconds(secondsFromCap));

        var rotation = await RotateAsync(token);

        Assert.Equal(succeeds, rotation is not null);
        if (rotation is not null)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            Assert.Null(await RotateAsync(rotation.RefreshToken));
        }
    }

    [Fact]
    public async Task Pruning_DeletesExpiredRowsButKeepsReuseEvidenceUntilTheFamilyCap()
    {
        var userId = await CreateUserAsync();
        var expired = await IssueAsync(userId);
        var original = await IssueAsync(userId);
        _time.Advance(TimeSpan.FromDays(6));
        var replacement = Assert.IsType<RefreshTokenRotation>(await RotateAsync(original));
        _time.Advance(TimeSpan.FromDays(1));
        await IssueAsync(userId);

        await PruneAsync();

        await using var context = _database.CreateDbContext();
        Assert.Equal(3, await context.RefreshTokens.CountAsync(token => token.UserId == userId));
        Assert.Null(await RotateAsync(expired));
        Assert.Null(await RotateAsync(original));
        Assert.Null(await RotateAsync(replacement.RefreshToken));

        _time.Advance(TimeSpan.FromDays(23));
        await PruneAsync();

        Assert.False(await context.RefreshTokens.AnyAsync(token => token.UserId == userId));
        Assert.Equal(0, await PruneAsync());
    }

    [Fact]
    public async Task ConcurrentPruningAndRotation_RejectExpiredFamiliesWithoutErrors()
    {
        var userId = await CreateUserAsync();
        var tokens = new List<string>();
        for (var i = 0; i < 20; i++)
            tokens.Add(await IssueAsync(userId));
        _time.Advance(TimeSpan.FromDays(6));
        var replacements = await Task.WhenAll(tokens.Select(RotateAsync));
        _time.Advance(TimeSpan.FromDays(24));

        var rotations = Task.WhenAll(replacements.Select(token => RotateAsync(token!.RefreshToken)));
        await Task.WhenAll(rotations, PruneAsync());

        Assert.All(await rotations, rotation => Assert.Null(rotation));
        await PruneAsync();
        await using var context = _database.CreateDbContext();
        Assert.False(await context.RefreshTokens.AnyAsync(token => token.UserId == userId));
    }

    private async Task<int> PruneAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IRefreshTokenStore>().PruneAsync();
    }

    private async Task<Guid> CreateUserAsync()
    {
        await using var context = _database.CreateDbContext();
        var user = new ApplicationUser { Id = Guid.NewGuid(), DisplayName = "Ada", UserName = $"{Guid.NewGuid():N}@example.com" };
        context.Users.Add(user);
        await context.SaveChangesAsync();
        return user.Id;
    }

    private async Task<string> IssueAsync(Guid userId)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IRefreshTokenStore>().IssueAsync(userId);
    }

    private async Task<RefreshTokenRotation?> RotateAsync(string token)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IRefreshTokenStore>().RotateAsync(token);
    }
}
