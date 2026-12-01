using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Abstractions;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;
using Cronotune.Infrastructure.Identity;
using Cronotune.Infrastructure.Persistence.Audit;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Persistence;

// StartAsync writes the seats, host and InProgress together (spec.md §4.3 DECIDED), so a failed start leaves no trace.
public class GameSessionRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static readonly DateTimeOffset StartedAt = new(2026, 10, 15, 18, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task Start_WritesTheSeatsHostStatusAndStartTime()
    {
        var session = await CreateStoredSessionAsync();
        var userId = Guid.NewGuid();
        Assert.True(session.TrySeat(session.CreatorIdentityId, isGuest: true, "Host", out var host));
        Assert.True(session.TrySeat(userId, isGuest: false, "Ada", out var guest));
        await CreateUserAsync(userId);

        await UsingRepositoryAsync(sessions => sessions.StartAsync(session, session.Players, StartedAt));

        await using var context = database.CreateDbContext();
        var stored = await context.GameSessions.SingleAsync(row => row.Id == session.Id);
        Assert.Equal(GameStatus.InProgress, stored.Status);
        Assert.Equal(host.Id, stored.HostPlayerId);
        Assert.Equal(StartedAt.UtcDateTime, stored.StartedAt);
        var seats = await context.GamePlayers.Where(row => row.SessionId == session.Id).OrderBy(row => row.TurnOrder).ToListAsync();
        Assert.Equal([host.Id, guest.Id], seats.Select(row => row.Id));
        Assert.Equal(["Host", "Ada"], seats.Select(row => row.DisplayName));
        Assert.Equal([session.CreatorIdentityId, null], seats.Select(row => row.GuestId));
        Assert.Equal([null, userId], seats.Select(row => row.UserId));
        Assert.Equal([0, 1], seats.Select(row => row.TurnOrder));
    }

    [Fact]
    public async Task Start_WhenASeatCannotBeWritten_LeavesTheSessionInLobbyWithNoSeats()
    {
        var session = await CreateStoredSessionAsync();
        Assert.True(session.TrySeat(session.CreatorIdentityId, isGuest: true, "Host", out var host));
        // Two seats with one turn order break the unique (session_id, turn_order) index part way through the write.
        GamePlayer clash = new(userId: null, guestId: Guid.NewGuid()) { DisplayName = "Clash", TurnOrder = host.TurnOrder };

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            UsingRepositoryAsync(sessions => sessions.StartAsync(session, [host, clash], StartedAt)));

        await using var context = database.CreateDbContext();
        var stored = await context.GameSessions.SingleAsync(row => row.Id == session.Id);
        Assert.Equal((GameStatus.Lobby, (Guid?)null, (DateTime?)null), (stored.Status, stored.HostPlayerId, stored.StartedAt));
        Assert.False(await context.GamePlayers.AnyAsync(row => row.SessionId == session.Id));
    }

    [Fact]
    public async Task MarkAbandoned_UpdatesOnlyTheRequestedSessionAndCanBeRetried()
    {
        var abandoned = await CreateStoredSessionAsync();
        var other = await CreateStoredSessionAsync();
        await UsingRepositoryAsync(sessions => sessions.MarkAbandonedAsync(abandoned.Id));
        await UsingRepositoryAsync(sessions => sessions.MarkAbandonedAsync(abandoned.Id));

        await using var context = database.CreateDbContext();
        Assert.Equal(GameStatus.Abandoned, (await context.GameSessions.SingleAsync(row => row.Id == abandoned.Id)).Status);
        Assert.Equal(GameStatus.Lobby, (await context.GameSessions.SingleAsync(row => row.Id == other.Id)).Status);
    }

    // A Solo game doesn't count (ADR-0012): its row closes so the room can play again, but nothing reaches
    // game_results or user_stats, which is all a profile's match history and stats read.
    [Fact]
    public async Task MarkFinishedWithoutResults_ClosesTheRow_AndLeavesResultsAndStatsUntouched()
    {
        var session = await CreateStoredSessionAsync();
        var userId = Guid.NewGuid();
        Assert.True(session.TrySeat(userId, isGuest: false, "Ada", out _));
        await CreateUserAsync(userId);
        await UsingRepositoryAsync(sessions => sessions.StartAsync(session, session.Players, StartedAt));
        var finishedAt = StartedAt.AddMinutes(20);

        await UsingRepositoryAsync(sessions => sessions.MarkFinishedWithoutResultsAsync(session.Id, finishedAt));
        await UsingRepositoryAsync(sessions => sessions.CreateNextAsync(session, Guid.NewGuid()));

        await using var context = database.CreateDbContext();
        var stored = await context.GameSessions.SingleAsync(row => row.Id == session.Id);
        Assert.Equal((GameStatus.Finished, (DateTime?)finishedAt.UtcDateTime), (stored.Status, stored.FinishedAt));
        Assert.False(await context.GameResults.AnyAsync(row => row.SessionId == session.Id));
        Assert.False(await context.UserStats.AnyAsync(row => row.UserId == userId));
    }

    [Fact]
    public async Task CreateNext_SharesTheRoomCodeWithTheGameItFollows_ButOnlyOneGamePerCodeIsOpen()
    {
        var session = await CreateStoredSessionAsync();
        var nextId = Guid.NewGuid();

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            UsingRepositoryAsync(sessions => sessions.CreateNextAsync(session, nextId)));
        await UsingRepositoryAsync(sessions => sessions.MarkAbandonedAsync(session.Id));
        await UsingRepositoryAsync(sessions => sessions.CreateNextAsync(session, nextId));

        await using var context = database.CreateDbContext();
        var rows = await context.GameSessions.Where(row => row.RoomCode == session.RoomCode.Value).ToListAsync();
        Assert.Equal([(session.Id, GameStatus.Abandoned), (nextId, GameStatus.Lobby)],
            rows.OrderBy(row => row.Id != session.Id).Select(row => (row.Id, row.Status)));
        Assert.All(rows, row => Assert.Equal((session.DeckId, 10), (row.DeckId, row.TargetCards)));
    }

    private async Task<GameSession> CreateStoredSessionAsync()
    {
        var deck = new Deck { Name = "Deck", Region = Region.ES, SourcePlaylistId = Guid.NewGuid().ToString("N"), IsActive = true };
        await using (var context = database.CreateDbContext())
        {
            context.Decks.Add(deck);
            await context.SaveChangesAsync();
        }

        var session = new GameSession
        {
            RoomCode = RoomCode.Generate(),
            DeckId = deck.Id,
            TargetCards = 10,
            CreatorIdentityId = Guid.NewGuid(),
        };
        await UsingRepositoryAsync(sessions => sessions.CreateAsync(session));
        return session;
    }

    // game_players.user_id references an account, so a registered seat needs a user row.
    private async Task CreateUserAsync(Guid userId)
    {
        await using var services = database.CreateServices();
        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var created = await users.CreateAsync(new ApplicationUser
        {
            Id = userId,
            UserName = $"{userId:N}@example.com",
            Email = $"{userId:N}@example.com",
            DisplayName = "Ada",
        });
        Assert.True(created.Succeeded);
    }

    private async Task UsingRepositoryAsync(Func<IGameSessionRepository, Task> action)
    {
        await using var services = database.CreateServices();
        await using var scope = services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<IGameSessionRepository>());
    }
}
