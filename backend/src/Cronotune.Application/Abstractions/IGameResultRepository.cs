namespace Cronotune.Application.Abstractions;

// The audit trail's only game-outcome record (spec.md §4.3, docs/adr/0001-in-memory-authority.md).
public interface IGameResultRepository
{
    // At GameEnded, results, registered-player stats and session completion commit together or not at all.
    // An exact repeat is a no-op. Conflicting existing results or a standing naming a seat outside the session throw
    // InvalidOperationException; empty standings or duplicate seats throw ArgumentException. Per-game counters increment
    // lifetime stats; guests never get a stats row.
    Task SaveResultsAsync(Guid sessionId, IReadOnlyCollection<FinalStanding> standings, CancellationToken cancellationToken = default);
}
