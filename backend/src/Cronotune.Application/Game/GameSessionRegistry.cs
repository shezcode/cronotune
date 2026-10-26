using System.Collections.Concurrent;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Application.Game;

// The live truth (spec.md §7.4): every room in memory, keyed by room code. Anything that mutates a session after
// creation goes through WithSessionAsync, which serialises callers per room. Sessions are created by REST with
// explicit ids, so there is no GetOrCreate.
public sealed class GameSessionRegistry(TimeProvider time)
{
    private readonly ConcurrentDictionary<string, GameSession> _sessions = new(StringComparer.Ordinal);

    public bool TryAdd(GameSession session)
    {
        // Stamped before the room is visible, so the scanner never sees it with no activity time.
        session.LastActivityAt = time.GetUtcNow();
        return _sessions.TryAdd(session.RoomCode.Value, session);
    }

    public bool TryGet(RoomCode roomCode, out GameSession? session) =>
        _sessions.TryGetValue(roomCode.Value, out session);

    // Marks the session removed before dropping it, so a caller already waiting on its lock sees it is gone.
    public bool Remove(RoomCode roomCode)
    {
        if (!_sessions.TryRemove(roomCode.Value, out var session))
        {
            return false;
        }

        session.IsRemoved = true;
        return true;
    }

    // A copy, so the deadline scanner can iterate while rooms are created and removed.
    public IReadOnlyList<GameSession> Snapshot() => [.. _sessions.Values];

    // Runs work holding the room's lock, so two hub calls for one room never interleave. The room can be removed
    // while a caller waits, so IsRemoved is checked again once the lock is held; work then does not run.
    public async Task<SessionWorkResult<T>> WithSessionAsync<T>(
        RoomCode roomCode, Func<GameSession, Task<T>> work, CancellationToken cancellationToken = default,
        bool recordActivity = true)
    {
        if (!_sessions.TryGetValue(roomCode.Value, out var session))
        {
            return SessionWorkResult<T>.NotFound;
        }

        await session.Gate.WaitAsync(cancellationToken);
        try
        {
            if (session.IsRemoved)
            {
                return SessionWorkResult<T>.NotFound;
            }

            if (recordActivity)
            {
                session.LastActivityAt = time.GetUtcNow();
            }
            return new SessionWorkResult<T>(true, await work(session));
        }
        finally
        {
            session.Gate.Release();
        }
    }

    // True when the room was found and the work ran.
    public async Task<bool> WithSessionAsync(
        RoomCode roomCode, Func<GameSession, Task> work, CancellationToken cancellationToken = default)
    {
        var result = await WithSessionAsync(roomCode, async session =>
        {
            await work(session);
            return true;
        }, cancellationToken);
        return result.Found;
    }
}

// Found is false when the room does not exist (or was removed while the caller waited); Value is then default.
public readonly record struct SessionWorkResult<T>(bool Found, T? Value)
{
    public static SessionWorkResult<T> NotFound => new(false, default);
}
