using Hitster.Application.Abstractions;
using Hitster.Application.Game;
using Hitster.Domain.ValueObjects;
using Hitster.Infrastructure.Persistence.Audit;
using Microsoft.EntityFrameworkCore;

namespace Hitster.Infrastructure.Persistence.Repositories;

internal sealed class GameSessionRepository(HitsterDbContext context) : IGameSessionRepository
{
    public Task<bool> RoomCodeExistsAsync(RoomCode roomCode, CancellationToken cancellationToken = default) =>
        context.GameSessions.AnyAsync(session => session.RoomCode == roomCode.Value, cancellationToken);

    public async Task CreateAsync(GameSession session, CancellationToken cancellationToken = default)
    {
        context.GameSessions.Add(new GameSessionRecord
        {
            Id = session.Id,
            RoomCode = session.RoomCode.Value,
            DeckId = session.DeckId,
            Status = GameStatus.Lobby,
            TargetCards = session.TargetCards,
        });
        await context.SaveChangesAsync(cancellationToken);
    }
}
