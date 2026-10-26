namespace Cronotune.Infrastructure.Persistence.Audit;

// spec.md §4.3 game_results: written once per player at GameEnded; the only persisted game-outcome record.
public class GameResult
{
    public Guid Id { get; init; }

    public Guid SessionId { get; init; }

    public Guid PlayerId { get; init; }

    public int FinalRank { get; init; }

    public int CardsAtEnd { get; init; }

    public bool Won { get; init; }
}
