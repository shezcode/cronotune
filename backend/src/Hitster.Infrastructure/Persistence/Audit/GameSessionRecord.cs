namespace Hitster.Infrastructure.Persistence.Audit;

// spec.md §4.3 game_sessions: audit metadata only. Rounds, placements and timelines are live truth and never
// persisted (docs/adr/0001-in-memory-authority.md).
public class GameSessionRecord
{
    public Guid Id { get; init; }

    public required string RoomCode { get; init; }

    public Guid DeckId { get; init; }

    public Guid? HostPlayerId { get; set; }

    public GameStatus Status { get; set; }

    public int TargetCards { get; init; } = 10;

    public DateTime CreatedAt { get; init; }

    public DateTime? StartedAt { get; set; }

    public DateTime? FinishedAt { get; set; }
}
