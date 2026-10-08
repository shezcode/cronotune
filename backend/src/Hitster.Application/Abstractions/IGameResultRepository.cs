namespace Hitster.Application.Abstractions;

// The audit trail's only game-outcome record (spec.md §4.3, docs/adr/0001-in-memory-authority.md).
public interface IGameResultRepository
{
    // Write-once, at GameEnded: every standing is saved together or none is. Throws InvalidOperationException if the
    // session already has results or a standing names a seat outside the session, and ArgumentException if the
    // standings are empty or name a seat twice.
    Task SaveResultsAsync(Guid sessionId, IReadOnlyCollection<FinalStanding> standings, CancellationToken cancellationToken = default);
}
