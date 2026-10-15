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

    // Guards the seat list until step 6.1 puts every mutation behind the session's semaphore.
    private readonly object _seatLock = new();

    public Guid Id { get; } = Guid.NewGuid();

    public required RoomCode RoomCode { get; init; }

    public required Guid DeckId { get; init; }

    public required int TargetCards { get; init; }

    public GamePhase Phase { get; set; } = GamePhase.Lobby;

    // The identity that created the room. It is the host once it has a seat (CONTEXT.md).
    public required Guid CreatorIdentityId { get; init; }

    // The host's seat id, or null until the creator joins. Step 9.4 reassigns it when the host disconnects.
    public Guid? HostSeatId { get; private set; }

    // A copy, so a caller can enumerate while another request seats someone.
    public IReadOnlyList<GamePlayer> Players
    {
        get
        {
            lock (_seatLock)
            {
                return [.. _players];
            }
        }
    }

    // Lobby seating (spec.md §6 Rooms): idempotent on the caller's identity, so a second call returns the same seat,
    // whatever the phase. A new identity is refused once the room is full or has left the lobby (there is no spectator
    // mode, §7.6). Turn order is the join order.
    public bool TrySeat(
        Guid identityId, bool isGuest, string displayName, [NotNullWhen(true)] out GamePlayer? seat)
    {
        lock (_seatLock)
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
}
