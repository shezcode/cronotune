using Hitster.Domain.ValueObjects;

namespace Hitster.Application.Game;

// Live room state. The database row is audit metadata, not the authority (spec.md §7.4).
public sealed class GameSession
{
    public Guid Id { get; } = Guid.NewGuid();

    public required RoomCode RoomCode { get; init; }

    public required Guid DeckId { get; init; }

    public required int TargetCards { get; init; }
}
