namespace Cronotune.Infrastructure.Persistence.Audit;

// spec.md §4.3 game_players: a deliberately thin seat record. Domain's GamePlayer carries a live Timeline and
// is never serialised; this row only remembers who sat where. Exactly one of UserId / GuestId is set.
public class GamePlayerRecord
{
    public Guid Id { get; init; }

    public Guid SessionId { get; init; }

    public Guid? UserId { get; init; }

    public Guid? GuestId { get; init; }

    public required string DisplayName { get; init; }

    public int TurnOrder { get; init; }

    public int Tokens { get; set; }

    public bool IsConnected { get; set; }

    public DateTime JoinedAt { get; init; }
}
