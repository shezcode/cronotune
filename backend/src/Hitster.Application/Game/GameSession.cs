using System.Diagnostics.CodeAnalysis;
using Hitster.Domain.Entities;
using Hitster.Domain.ValueObjects;

namespace Hitster.Application.Game;

// Live room state. The database row is audit metadata, not the authority (spec.md §7.4).
public sealed class GameSession
{
    // spec.md §6 Rooms: a room is full at 8 players.
    public const int MaxPlayers = 8;

    private readonly List<GamePlayer> _players = [];

    private volatile bool _isRemoved;

    private long _lastActivityUtcTicks;

    // Serialises every read and write of the seat list and round state; taken only through
    // GameSessionRegistry.WithSessionAsync.
    internal SemaphoreSlim Gate { get; } = new(1, 1);

    public Guid Id { get; } = Guid.NewGuid();

    public required RoomCode RoomCode { get; init; }

    public required Guid DeckId { get; init; }

    public required int TargetCards { get; init; }

    public GamePhase Phase { get; set; } = GamePhase.Lobby;

    // Set by the registry when the room is dropped; work that waited for the lock checks it before running.
    public bool IsRemoved
    {
        get => _isRemoved;
        internal set => _isRemoved = value;
    }

    // When the registry last added the room or ran work under its lock. Lobby idle expiry reads it (step 6.4) without
    // the lock, so it is held as one 64-bit value: a DateTimeOffset is 16 bytes and a read could tear.
    public DateTimeOffset LastActivityAt
    {
        get => new(Volatile.Read(ref _lastActivityUtcTicks), TimeSpan.Zero);
        internal set => Volatile.Write(ref _lastActivityUtcTicks, value.UtcTicks);
    }

    // When the current phase times out; null while there is nothing to time (Lobby, Ended). One deadline per
    // session gives the scanner one rule (spec.md §7.5).
    public DateTimeOffset? PhaseDeadline { get; set; }

    // The current round (CONTEXT.md). A skip keeps all three; null/0 until the first turn starts.
    public Guid? RoundId { get; set; }

    public int RoundNumber { get; set; }

    // The seat whose turn it is.
    public Guid? ActivePlayerId { get; set; }

    // The mystery track. Its identity must NEVER reach a client before RoundResolved (spec.md §7.4, §9).
    public Track? CurrentTrack { get; set; }

    // The identity that created the room. It is the host once it has a seat (CONTEXT.md).
    public required Guid CreatorIdentityId { get; init; }

    // The host's seat id, or null until the creator joins. Step 9.4 reassigns it when the host disconnects.
    public Guid? HostSeatId { get; private set; }

    // A copy, so a caller can enumerate while the seat list changes. Call under the room's lock.
    public IReadOnlyList<GamePlayer> Players => [.. _players];

    // Lobby seating (spec.md §6 Rooms): idempotent on the caller's identity, so a second call returns the same seat,
    // whatever the phase. A new identity is refused once the room is full or has left the lobby (there is no spectator
    // mode, §7.6). Turn order is the join order. Call under the room's lock.
    public bool TrySeat(
        Guid identityId, bool isGuest, string displayName, [NotNullWhen(true)] out GamePlayer? seat)
    {
        var existing = _players.FirstOrDefault(player => player.IdentityId == identityId);
        if (existing is not null)
        {
            seat = existing;
            return true;
        }

        if (Phase != GamePhase.Lobby || _players.Count >= MaxPlayers)
        {
            seat = null;
            return false;
        }

        seat = new GamePlayer(userId: isGuest ? null : identityId, guestId: isGuest ? identityId : null)
        {
            DisplayName = displayName,
            // One past the highest, not the count, so a seat that left never leaves a duplicate behind.
            TurnOrder = _players.Count == 0 ? 0 : _players.Max(player => player.TurnOrder) + 1,
            // Seated over REST; the seat connects when its owner attaches over the hub (spec.md §6 Rooms).
            IsConnected = false,
        };
        if (identityId == CreatorIdentityId)
        {
            HostSeatId = seat.Id;
            seat.IsReady = true;
        }

        _players.Add(seat);
        return true;
    }
}
