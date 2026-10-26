using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Domain.Entities;
using Cronotune.Infrastructure.Identity;
using Cronotune.Infrastructure.Persistence.Audit;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Cronotune.Api.Tests.Persistence;

public class GameAuditMappingTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task SessionWithAUserSeatAndAGuestSeat_RoundTripsWithItsResults()
    {
        var deckId = await AddDeckAsync();
        var userId = await CreateUserAsync("dee@example.com");
        var guestId = Guid.NewGuid();
        var startedAt = new DateTime(2026, 9, 20, 18, 0, 0, DateTimeKind.Utc);
        var session = NewSession(deckId, "ABC234");
        var userSeat = NewSeat(session.Id, turnOrder: 0, userId: userId, displayName: "Dee");
        var guestSeat = NewSeat(session.Id, turnOrder: 1, guestId: guestId, displayName: "Guest 7");

        await using (var context = database.CreateDbContext())
        {
            context.GameSessions.Add(session);
            context.GamePlayers.AddRange(userSeat, guestSeat);
            await context.SaveChangesAsync();

            session.HostPlayerId = userSeat.Id;
            session.Status = GameStatus.Finished;
            session.StartedAt = startedAt;
            session.FinishedAt = startedAt.AddMinutes(14);
            userSeat.Tokens = 2;
            context.GameResults.AddRange(
                NewResult(session.Id, userSeat.Id),
                NewResult(session.Id, guestSeat.Id, finalRank: 2, cardsAtEnd: 7, won: false));
            await context.SaveChangesAsync();
        }

        await using (var context = database.CreateDbContext())
        {
            var stored = await context.GameSessions.SingleAsync(s => s.Id == session.Id);
            Assert.Equal("ABC234", stored.RoomCode);
            Assert.Equal(deckId, stored.DeckId);
            Assert.Equal(userSeat.Id, stored.HostPlayerId);
            Assert.Equal(GameStatus.Finished, stored.Status);
            Assert.Equal(10, stored.TargetCards);
            Assert.Equal(startedAt, stored.StartedAt);
            Assert.Equal(startedAt.AddMinutes(14), stored.FinishedAt);

            var seats = await context.GamePlayers.Where(p => p.SessionId == session.Id).OrderBy(p => p.TurnOrder).ToListAsync();
            Assert.Equal([userId, null], seats.Select(p => p.UserId));
            Assert.Equal([null, guestId], seats.Select(p => p.GuestId));
            Assert.Equal(["Dee", "Guest 7"], seats.Select(p => p.DisplayName));
            Assert.Equal(2, seats[0].Tokens);

            var results = await context.GameResults.Where(r => r.SessionId == session.Id).OrderBy(r => r.FinalRank).ToListAsync();
            Assert.Equal([(1, 10, true), (2, 7, false)], results.Select(r => (r.FinalRank, r.CardsAtEnd, r.Won)));
            Assert.Equal([userSeat.Id, guestSeat.Id], results.Select(r => r.PlayerId));
        }
    }

    [Fact]
    public async Task Seat_WithBothIdentities_IsRejectedByTheDatabase()
    {
        var session = await AddSessionAsync("BOTH22");
        var userId = await CreateUserAsync("both@example.com");

        await using var context = database.CreateDbContext();
        context.GamePlayers.Add(NewSeat(session.Id, turnOrder: 0, userId: userId, guestId: Guid.NewGuid()));

        await AssertViolationAsync(PostgresErrorCodes.CheckViolation, "ck_game_players_exactly_one_identity", () => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Seat_WithNeitherIdentity_IsRejectedByTheDatabase()
    {
        var session = await AddSessionAsync("NONE22");

        await using var context = database.CreateDbContext();
        context.GamePlayers.Add(NewSeat(session.Id, turnOrder: 0));

        await AssertViolationAsync(PostgresErrorCodes.CheckViolation, "ck_game_players_exactly_one_identity", () => context.SaveChangesAsync());
    }

    [Fact]
    public async Task RoomCode_IsUnique()
    {
        var deckId = await AddDeckAsync();

        await using var context = database.CreateDbContext();
        context.GameSessions.Add(NewSession(deckId, "DUPE22"));
        context.GameSessions.Add(NewSession(deckId, "DUPE22"));

        await AssertViolationAsync(PostgresErrorCodes.UniqueViolation, "ix_game_sessions_room_code", () => context.SaveChangesAsync());
    }

    [Fact]
    public async Task TargetCards_DefaultsToTenInTheDatabase_AndRejectsZero()
    {
        var deckId = await AddDeckAsync();
        await using (var context = database.CreateDbContext())
        {
            await context.Database.ExecuteSqlAsync($"""
                INSERT INTO game_sessions (id, room_code, deck_id, status)
                VALUES ({Guid.NewGuid()}, 'TEN222', {deckId}, 'Lobby')
                """);
            Assert.Equal(10, await context.GameSessions.Where(s => s.RoomCode == "TEN222").Select(s => s.TargetCards).SingleAsync());
        }

        await using var zeroContext = database.CreateDbContext();
        var zero = NewSession(deckId, "ZERO22");
        zeroContext.GameSessions.Add(new GameSessionRecord
        {
            Id = zero.Id, RoomCode = zero.RoomCode, DeckId = deckId, Status = GameStatus.Lobby, TargetCards = 0,
        });

        await AssertViolationAsync(PostgresErrorCodes.CheckViolation, "ck_game_sessions_target_cards_positive", () => zeroContext.SaveChangesAsync());
    }

    [Fact]
    public async Task SecondResultForTheSamePlayer_IsRejected()
    {
        var session = await AddSessionAsync("ONCE22");
        var seat = NewSeat(session.Id, turnOrder: 0, guestId: Guid.NewGuid());

        await using var context = database.CreateDbContext();
        context.GamePlayers.Add(seat);
        context.GameResults.Add(NewResult(session.Id, seat.Id));
        await context.SaveChangesAsync();

        context.GameResults.Add(NewResult(session.Id, seat.Id));

        await AssertViolationAsync(PostgresErrorCodes.UniqueViolation, "ix_game_results_session_id_player_id", () => context.SaveChangesAsync());
    }

    private static GameResult NewResult(Guid sessionId, Guid playerId, int finalRank = 1, int cardsAtEnd = 10, bool won = true) => new()
    {
        SessionId = sessionId, PlayerId = playerId, FinalRank = finalRank, CardsAtEnd = cardsAtEnd, Won = won,
    };

    private static GameSessionRecord NewSession(Guid deckId, string roomCode) => new()
    {
        Id = Guid.NewGuid(), RoomCode = roomCode, DeckId = deckId, Status = GameStatus.Lobby,
        CreatedAt = new DateTime(2026, 9, 20, 17, 45, 0, DateTimeKind.Utc),
    };

    private static GamePlayerRecord NewSeat(
        Guid sessionId, int turnOrder, Guid? userId = null, Guid? guestId = null, string displayName = "Player") => new()
    {
        Id = Guid.NewGuid(), SessionId = sessionId, UserId = userId, GuestId = guestId, DisplayName = displayName,
        TurnOrder = turnOrder, IsConnected = true, JoinedAt = new DateTime(2026, 9, 20, 17, 50, 0, DateTimeKind.Utc),
    };

    private async Task<Guid> AddDeckAsync()
    {
        var deck = new Deck { Name = "Audit deck", Region = Region.EN, SourcePlaylistId = Guid.NewGuid().ToString("N"), IsActive = true };
        await using var context = database.CreateDbContext();
        context.Decks.Add(deck);
        await context.SaveChangesAsync();
        return deck.Id;
    }

    private async Task<GameSessionRecord> AddSessionAsync(string roomCode)
    {
        var session = NewSession(await AddDeckAsync(), roomCode);
        await using var context = database.CreateDbContext();
        context.GameSessions.Add(session);
        await context.SaveChangesAsync();
        return session;
    }

    private async Task<Guid> CreateUserAsync(string email)
    {
        await using var services = database.CreateServices();
        await using var scope = services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, DisplayName = "Audit User" };

        var result = await userManager.CreateAsync(user, "Str0ng!Passw0rd");
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(error => error.Description)));
        return user.Id;
    }

    private static async Task AssertViolationAsync(string sqlState, string constraint, Func<Task> save)
    {
        var failure = await Assert.ThrowsAsync<DbUpdateException>(save);
        var postgres = Assert.IsType<PostgresException>(failure.InnerException);
        Assert.Equal(sqlState, postgres.SqlState);
        Assert.Equal(constraint, postgres.ConstraintName);
    }
}
