using Cronotune.Domain.Entities;

namespace Cronotune.Application.Abstractions;

// The catalogue's tracks (spec.md §4.1), as the seeder (§8.1) and the admin verification queue (§6) need them.
public interface ITrackRepository
{
    // deezer_id is indexed but not unique: two Spotify releases of one recording can match the same Deezer track,
    // so every holder is returned rather than an arbitrary one.
    Task<IReadOnlyList<Track>> GetByDeezerIdAsync(long deezerId, CancellationToken cancellationToken = default);

    Task<Track?> GetBySpotifyIdAsync(string spotifyId, CancellationToken cancellationToken = default);

    // Every track linked to the deck, playable or not, by artist then title. Server-side only: clients never see a
    // deck's track listing (spec.md §6 Decks).
    Task<IReadOnlyList<Track>> GetByDeckAsync(Guid deckId, CancellationToken cancellationToken = default);

    // Idempotent on spotify_id (spec.md §8.1 seed): inserts the track, or overwrites every catalogue field of the
    // stored one and returns it with its existing Id. updated_at always advances, so it records the last seed.
    Task<Track> UpsertAsync(Track track, CancellationToken cancellationToken = default);

    // The admin verification queue: tracks with year_verified = false, oldest first.
    Task<IReadOnlyList<Track>> GetUnverifiedAsync(int offset, int limit, CancellationToken cancellationToken = default);
}
