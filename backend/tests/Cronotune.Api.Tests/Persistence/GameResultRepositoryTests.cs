using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Abstractions;
using Cronotune.Domain.Entities;
using Cronotune.Infrastructure.Persistence.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Persistence;

public class GameResultRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task SaveResults_WritesOneRowPerStanding()
    {
        var (sessionId, seats) = await AddFinishedSessionAsync(seatCount: 3);

        await UsingRepositoryAsync(results => results.SaveResultsAsync(sessionId,
        [
            new FinalStanding(seats[0], FinalRank: 1, CardsAtEnd: 10, Won: true),
            new FinalStanding(seats[1], FinalRank: 2, CardsAtEnd: 6, Won: false),
            new FinalStanding(seats[2], FinalRank: 2, CardsAtEnd: 6, Won: false),
        ]));

        var stored = await ReadResultsAsync(sessionId);
        Assert.Equal(
            [(seats[0], 1, 10, true), (seats[1], 2, 6, false), (seats[2], 2, 6, false)],
            stored.OrderBy(r => Array.IndexOf(seats, r.PlayerId)).Select(r => (r.PlayerId, r.FinalRank, r.CardsAtEnd, r.Won)));
    }

    [Fact]
    public async Task SaveResults_IdenticalStandingsTwice_LeavesOneRowPerSeat()
    {
        var (sessionId, seats) = await AddFinishedSessionAsync(seatCount: 2);
        FinalStanding[] standings =
        [
            new FinalStanding(seats[0], 1, 10, true),
            new FinalStanding(seats[1], 2, 6, false),
        ];

        await UsingRepositoryAsync(results => results.SaveResultsAsync(sessionId, standings));
        await UsingRepositoryAsync(results => results.SaveResultsAsync(sessionId, standings));

        var stored = await ReadResultsAsync(sessionId);
        Assert.Equal(2, stored.Count);
        Assert.Equal(seats.Order(), stored.Select(result => result.PlayerId).Order());
    }

    [Fact]
    public async Task SaveResults_ASecondTime_IsRejectedAndKeepsTheFirstResults()
    {
        var (sessionId, seats) = await AddFinishedSessionAsync(seatCount: 2);
        await UsingRepositoryAsync(results => results.SaveResultsAsync(sessionId, [new FinalStanding(seats[0], 1, 10, true)]));

        // A different seat, so the per-player unique index alone would not catch it.
        await Assert.ThrowsAsync<InvalidOperationException>(() => UsingRepositoryAsync(results =>
            results.SaveResultsAsync(sessionId, [new FinalStanding(seats[1], 1, 10, true)])));

        var stored = Assert.Single(await ReadResultsAsync(sessionId));
        Assert.Equal(seats[0], stored.PlayerId);
    }

    [Theory]
    [InlineData(2, 10, true)]
    [InlineData(1, 9, true)]
    [InlineData(1, 10, false)]
    public async Task SaveResults_SecondTimeWithDifferentOutcome_IsRejectedAndKeepsTheFirstResults(
        int rank, int cards, bool won)
    {
        var (sessionId, seats) = await AddFinishedSessionAsync(seatCount: 1);
        await UsingRepositoryAsync(results => results.SaveResultsAsync(sessionId,
            [new FinalStanding(seats[0], 1, 10, true)]));

        await Assert.ThrowsAsync<InvalidOperationException>(() => UsingRepositoryAsync(results =>
            results.SaveResultsAsync(sessionId, [new FinalStanding(seats[0], rank, cards, won)])));

        var stored = Assert.Single(await ReadResultsAsync(sessionId));
        Assert.Equal((seats[0], 1, 10, true), (stored.PlayerId, stored.FinalRank, stored.CardsAtEnd, stored.Won));
    }

    [Fact]
    public async Task SaveResults_NamingASeatFromAnotherSession_IsRejectedAndWritesNothing()
    {
        var (sessionId, seats) = await AddFinishedSessionAsync(seatCount: 1);
        var (_, otherSeats) = await AddFinishedSessionAsync(seatCount: 1);

        await Assert.ThrowsAsync<InvalidOperationException>(() => UsingRepositoryAsync(results =>
            results.SaveResultsAsync(sessionId,
            [
                new FinalStanding(seats[0], 1, 10, true),
                new FinalStanding(otherSeats[0], 2, 4, false),
            ])));

        Assert.Empty(await ReadResultsAsync(sessionId));
    }

    [Fact]
    public async Task SaveResults_WithNoStandings_Throws()
    {
        var (sessionId, _) = await AddFinishedSessionAsync(seatCount: 1);

        await Assert.ThrowsAsync<ArgumentException>(() => UsingRepositoryAsync(results => results.SaveResultsAsync(sessionId, [])));
    }

    [Fact]
    public async Task SaveResults_NamingASeatTwice_ThrowsAndWritesNothing()
    {
        var (sessionId, seats) = await AddFinishedSessionAsync(seatCount: 1);

        await Assert.ThrowsAsync<ArgumentException>(() => UsingRepositoryAsync(results => results.SaveResultsAsync(sessionId,
        [
            new FinalStanding(seats[0], 1, 10, true),
            new FinalStanding(seats[0], 2, 9, false),
        ])));

        Assert.Empty(await ReadResultsAsync(sessionId));
    }

    private async Task<(Guid SessionId, Guid[] Seats)> AddFinishedSessionAsync(int seatCount)
    {
        var deck = new Deck { Id = Guid.NewGuid(), Name = "Results deck", Region = Region.EN, SourcePlaylistId = Guid.NewGuid().ToString("N"), IsActive = true };
        var session = new GameSessionRecord
        {
            Id = Guid.NewGuid(), RoomCode = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), DeckId = deck.Id,
            Status = GameStatus.Finished,
        };
        var seats = Enumerable.Range(0, seatCount)
            .Select(turnOrder => new GamePlayerRecord
            {
                Id = Guid.NewGuid(), SessionId = session.Id, GuestId = Guid.NewGuid(), DisplayName = $"Guest {turnOrder}",
                TurnOrder = turnOrder,
            })
            .ToArray();

        await using var context = database.CreateDbContext();
        context.Decks.Add(deck);
        context.GameSessions.Add(session);
        context.GamePlayers.AddRange(seats);
        await context.SaveChangesAsync();
        return (session.Id, seats.Select(seat => seat.Id).ToArray());
    }

    private async Task<List<GameResult>> ReadResultsAsync(Guid sessionId)
    {
        await using var context = database.CreateDbContext();
        return await context.GameResults.Where(result => result.SessionId == sessionId).ToListAsync();
    }

    private async Task UsingRepositoryAsync(Func<IGameResultRepository, Task> action)
    {
        await using var services = database.CreateServices();
        await using var scope = services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<IGameResultRepository>());
    }
}
