using Hitster.Application.Abstractions;
using Hitster.Infrastructure.Persistence.Audit;
using Microsoft.EntityFrameworkCore;

namespace Hitster.Infrastructure.Persistence.Repositories;

internal sealed class GameResultRepository(HitsterDbContext context) : IGameResultRepository
{
    // The checks run before the single SaveChanges, which inserts every row in one transaction. Only a room's one
    // GameEnded calls this, so they don't race; ix_game_results_session_id_player_id still backs them per seat.
    public async Task SaveResultsAsync(
        Guid sessionId, IReadOnlyCollection<FinalStanding> standings, CancellationToken cancellationToken = default)
    {
        if (standings.Count == 0)
        {
            throw new ArgumentException("A finished game has at least one standing.", nameof(standings));
        }

        var playerIds = standings.Select(standing => standing.PlayerId).ToHashSet();
        if (playerIds.Count != standings.Count)
        {
            throw new ArgumentException("Each seat has exactly one standing.", nameof(standings));
        }

        if (await context.GameResults.AnyAsync(result => result.SessionId == sessionId, cancellationToken))
        {
            throw new InvalidOperationException($"Game session {sessionId} already has results; they are written once.");
        }

        var seatsInSession = await context.GamePlayers
            .CountAsync(player => player.SessionId == sessionId && playerIds.Contains(player.Id), cancellationToken);
        if (seatsInSession != playerIds.Count)
        {
            throw new InvalidOperationException($"Every standing must name a seat of game session {sessionId}.");
        }

        context.GameResults.AddRange(standings.Select(standing => new GameResult
        {
            SessionId = sessionId,
            PlayerId = standing.PlayerId,
            FinalRank = standing.FinalRank,
            CardsAtEnd = standing.CardsAtEnd,
            Won = standing.Won,
        }));
        await context.SaveChangesAsync(cancellationToken);
    }
}
