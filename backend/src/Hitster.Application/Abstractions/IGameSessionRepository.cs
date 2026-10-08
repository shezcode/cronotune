using Hitster.Application.Game;
using Hitster.Domain.ValueObjects;

namespace Hitster.Application.Abstractions;

// Persists the session's audit metadata; GameSessionRegistry remains the live truth (spec.md §7.4).
public interface IGameSessionRepository
{
    Task<bool> RoomCodeExistsAsync(RoomCode roomCode, CancellationToken cancellationToken = default);

    Task CreateAsync(GameSession session, CancellationToken cancellationToken = default);
}
