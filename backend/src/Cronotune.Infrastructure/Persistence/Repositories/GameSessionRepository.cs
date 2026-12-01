using Cronotune.Application.Abstractions;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;
using Cronotune.Infrastructure.Persistence.Audit;
using Microsoft.EntityFrameworkCore;

namespace Cronotune.Infrastructure.Persistence.Repositories;

internal sealed class GameSessionRepository(CronotuneDbContext context) : IGameSessionRepository
{
    public Task<bool> RoomCodeExistsAsync(RoomCode roomCode, CancellationToken cancellationToken = default) =>
        context.GameSessions.AnyAsync(session => session.RoomCode == roomCode.Value, cancellationToken);

    public Task CreateAsync(GameSession session, CancellationToken cancellationToken = default) =>
        AddLobbyRowAsync(session, session.Id, cancellationToken);

    public Task CreateNextAsync(GameSession session, Guid nextSessionId, CancellationToken cancellationToken = default) =>
        AddLobbyRowAsync(session, nextSessionId, cancellationToken);

    private async Task AddLobbyRowAsync(GameSession session, Guid sessionId, CancellationToken cancellationToken)
    {
        context.GameSessions.Add(new GameSessionRecord
        {
            Id = sessionId,
            RoomCode = session.RoomCode.Value,
            DeckId = session.DeckId,
            Status = GameStatus.Lobby,
            TargetCards = session.TargetCards,
        });
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task MarkAbandonedAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        await context.GameSessions.Where(session => session.Id == sessionId)
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.Status, GameStatus.Abandoned), cancellationToken);
    }

    public async Task MarkFinishedWithoutResultsAsync(
        Guid sessionId, DateTimeOffset finishedAt, CancellationToken cancellationToken = default)
    {
        await context.GameSessions.Where(session => session.Id == sessionId)
            .ExecuteUpdateAsync(update => update
                .SetProperty(session => session.Status, GameStatus.Finished)
                .SetProperty(session => session.FinishedAt, finishedAt.UtcDateTime), cancellationToken);
    }

    // One SaveChanges, so the seat rows and the session update commit together or not at all.
    public async Task StartAsync(
        GameSession session, IReadOnlyList<GamePlayer> seats, DateTimeOffset startedAt,
        CancellationToken cancellationToken = default)
    {
        var stored = await context.GameSessions.SingleAsync(record => record.Id == session.Id, cancellationToken);
        context.GamePlayers.AddRange(seats.Select(seat => new GamePlayerRecord
        {
            Id = seat.Id,
            SessionId = session.Id,
            UserId = seat.UserId,
            GuestId = seat.GuestId,
            DisplayName = seat.DisplayName,
            TurnOrder = seat.TurnOrder,
            Tokens = seat.Tokens,
            IsConnected = seat.IsConnected,
        }));
        // The host may have changed the deck in the lobby since the row was written.
        stored.DeckId = session.DeckId;
        stored.TargetCards = session.TargetCards;
        stored.HostPlayerId = session.HostSeatId;
        stored.Status = GameStatus.InProgress;
        stored.StartedAt = startedAt.UtcDateTime;
        await context.SaveChangesAsync(cancellationToken);
    }
}
