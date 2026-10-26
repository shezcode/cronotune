using Cronotune.Domain.Entities;

namespace Cronotune.Application.Abstractions;

// The catalogue's decks (spec.md §4.1). Never hands out a deck's track listing (§6 Decks).
public interface IDeckRepository
{
    // Decks whose is_active flag is set, by name. The flag records the activation threshold (Deck.MeetsActivationThreshold);
    // the seeder and the admin rebuild set it, so readers never recompute it.
    Task<IReadOnlyList<Deck>> GetActiveDecksAsync(CancellationToken cancellationToken = default);

    // Any deck, active or not, so callers can tell "no such deck" from "not playable yet".
    Task<Deck?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    // How many tracks a game could draw from each deck: those with a Deezer id (Track.IsPlayable). Every requested
    // deck is present in the result, with 0 for an empty one.
    Task<IReadOnlyDictionary<Guid, int>> CountPlayableTracksAsync(IReadOnlyCollection<Guid> deckIds, CancellationToken cancellationToken = default);

    // The tracks a game draws from (Track.IsPlayable). Server-side only: a deck's listing never reaches a client.
    Task<IReadOnlyList<Track>> GetPlayableTracksAsync(Guid deckId, CancellationToken cancellationToken = default);

    // Idempotent on source_playlist_id (spec.md §8.1 seed): creates the deck, or overwrites the stored one's name,
    // region and is_active and returns it with its existing Id. Its deck_tracks become exactly trackIds, in the same
    // transaction.
    Task<Deck> UpsertAsync(Deck deck, IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken = default);
}
