using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Application.Abstractions;

// Persists the session's audit metadata; GameSessionRegistry remains the live truth (spec.md §7.4).
public interface IGameSessionRepository
{
    Task<bool> RoomCodeExistsAsync(RoomCode roomCode, CancellationToken cancellationToken = default);

    Task CreateAsync(GameSession session, CancellationToken cancellationToken = default);

    // The lobby row of the room's next game, under nextSessionId, written before the live session returns to the
    // lobby. The finished game's row is left as it is.
    Task CreateNextAsync(GameSession session, Guid nextSessionId, CancellationToken cancellationToken = default);

    Task MarkAbandonedAsync(Guid sessionId, CancellationToken cancellationToken = default);

    // spec.md §4.3 DECIDED: the seats' game_players rows, the deck played, host_player_id, status InProgress and
    // started_at, in one transaction, so a failure writes none of them.
    Task StartAsync(
        GameSession session, IReadOnlyList<GamePlayer> seats, DateTimeOffset startedAt,
        CancellationToken cancellationToken = default);
}
