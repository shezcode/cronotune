namespace Cronotune.Infrastructure.Persistence;

// spec.md §4.1 deck_tracks. A persistence-only join row: Domain's Deck deliberately carries no track collection.
public class DeckTrack
{
    public Guid DeckId { get; init; }

    public Guid TrackId { get; init; }
}
