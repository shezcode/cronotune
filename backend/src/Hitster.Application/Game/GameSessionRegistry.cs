using System.Collections.Concurrent;
using Hitster.Domain.ValueObjects;

namespace Hitster.Application.Game;

// Thin registry for room creation. Step 6.1 adds each session's concurrency gate and round state.
public sealed class GameSessionRegistry
{
    private readonly ConcurrentDictionary<string, GameSession> _sessions = new(StringComparer.Ordinal);

    public bool TryAdd(GameSession session) => _sessions.TryAdd(session.RoomCode.Value, session);

    public bool TryGet(RoomCode roomCode, out GameSession? session) =>
        _sessions.TryGetValue(roomCode.Value, out session);

    public bool Remove(RoomCode roomCode) => _sessions.TryRemove(roomCode.Value, out _);
}
