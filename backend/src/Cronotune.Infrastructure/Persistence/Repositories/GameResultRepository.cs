using Cronotune.Application.Abstractions;
using Cronotune.Infrastructure.Persistence.Audit;
using Microsoft.EntityFrameworkCore;

namespace Cronotune.Infrastructure.Persistence.Repositories;

internal sealed class GameResultRepository(CronotuneDbContext context, TimeProvider time) : IGameResultRepository
{
    // The coordinator serialises completion per room. The transaction covers results, session completion and
    // stats; ix_game_results_session_id_player_id additionally guards against duplicate results per seat.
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

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var existing = await context.GameResults.Where(result => result.SessionId == sessionId).ToListAsync(cancellationToken);
        if (existing.Count > 0)
        {
            var byPlayerId = existing.ToDictionary(result => result.PlayerId);
            if (byPlayerId.Count == standings.Count && standings.All(standing =>
                byPlayerId.TryGetValue(standing.PlayerId, out var result)
                && result.FinalRank == standing.FinalRank
                && result.CardsAtEnd == standing.CardsAtEnd
                && result.Won == standing.Won))
            {
                return;
            }

            throw new InvalidOperationException($"Game session {sessionId} already has different results.");
        }

        var seats = await context.GamePlayers
            .Where(player => player.SessionId == sessionId && playerIds.Contains(player.Id)).ToListAsync(cancellationToken);
        if (seats.Count != playerIds.Count)
        {
            throw new InvalidOperationException($"Every standing must name a seat of game session {sessionId}.");
        }

        var session = await context.GameSessions.SingleAsync(row => row.Id == sessionId, cancellationToken);
        session.Status = GameStatus.Finished;
        session.FinishedAt = time.GetUtcNow().UtcDateTime;
        context.GameResults.AddRange(standings.Select(standing => new GameResult
        {
            SessionId = sessionId,
            PlayerId = standing.PlayerId,
            FinalRank = standing.FinalRank,
            CardsAtEnd = standing.CardsAtEnd,
            Won = standing.Won,
        }));
        await context.SaveChangesAsync(cancellationToken);
        foreach (var standing in standings)
        {
            var seat = seats.Single(player => player.Id == standing.PlayerId);
            if (seat.UserId is not { } userId) { continue; }

            // Atomic increments also preserve stats if this identity finishes two different rooms concurrently.
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO user_stats (user_id, games_played, games_won, cards_placed, cards_correct, tokens_earned)
                VALUES ({userId}, 1, {(standing.Won ? 1 : 0)}, {standing.CardsPlaced}, {standing.CardsCorrect}, {standing.TokensEarned})
                ON CONFLICT (user_id) DO UPDATE SET
                    games_played = user_stats.games_played + EXCLUDED.games_played,
                    games_won = user_stats.games_won + EXCLUDED.games_won,
                    cards_placed = user_stats.cards_placed + EXCLUDED.cards_placed,
                    cards_correct = user_stats.cards_correct + EXCLUDED.cards_correct,
                    tokens_earned = user_stats.tokens_earned + EXCLUDED.tokens_earned
                """, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }
}
