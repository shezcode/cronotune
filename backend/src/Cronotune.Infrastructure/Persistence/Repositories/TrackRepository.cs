using Cronotune.Application.Abstractions;
using Cronotune.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Cronotune.Infrastructure.Persistence.Repositories;

internal sealed class TrackRepository(CronotuneDbContext context) : ITrackRepository
{
    public async Task<IReadOnlyList<Track>> GetByDeezerIdAsync(long deezerId, CancellationToken cancellationToken = default) =>
        await context.Tracks.AsNoTracking().Where(track => track.DeezerId == deezerId).ToListAsync(cancellationToken);

    public Task<Track?> GetBySpotifyIdAsync(string spotifyId, CancellationToken cancellationToken = default) =>
        context.Tracks.AsNoTracking().SingleOrDefaultAsync(track => track.SpotifyId == spotifyId, cancellationToken);

    public async Task<IReadOnlyList<Track>> GetByDeckAsync(Guid deckId, CancellationToken cancellationToken = default) =>
        await context.Tracks.AsNoTracking()
            .Where(track => context.DeckTracks.Any(link => link.DeckId == deckId && link.TrackId == track.Id))
            .OrderBy(track => track.Artist)
            .ThenBy(track => track.Title)
            .ToListAsync(cancellationToken);

    // Load-then-save rather than INSERT ... ON CONFLICT, so CronotuneDbContext stamps the timestamps. The seeder is the only
    // writer and runs one command at a time, so two upserts of one spotify_id never race.
    public async Task<Track> UpsertAsync(Track track, CancellationToken cancellationToken = default)
    {
        var stored = await context.Tracks.SingleOrDefaultAsync(existing => existing.SpotifyId == track.SpotifyId, cancellationToken);
        if (stored is null)
        {
            context.Tracks.Add(track);
            await context.SaveChangesAsync(cancellationToken);
            return track;
        }

        stored.DeezerId = track.DeezerId;
        stored.Title = track.Title;
        stored.Artist = track.Artist;
        stored.ReleaseYear = track.ReleaseYear;
        stored.YearSource = track.YearSource;
        stored.YearVerified = track.YearVerified;
        stored.DurationMs = track.DurationMs;
        stored.MatchConfidence = track.MatchConfidence;

        // Marks the track Modified even when nothing changed, so SaveChanges stamps updated_at as the last seed.
        context.Entry(stored).Property(CronotuneDbContext.UpdatedAt).IsModified = true;
        await context.SaveChangesAsync(cancellationToken);
        return stored;
    }

    // Offset paging is enough for a queue of tens of tracks (spec.md §8.3); ix_tracks_unverified_year matches this order.
    public async Task<IReadOnlyList<Track>> GetUnverifiedAsync(int offset, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        return await context.Tracks.AsNoTracking()
            .Where(track => !track.YearVerified)
            .OrderBy(track => EF.Property<DateTime>(track, CronotuneDbContext.CreatedAt))
            .ThenBy(track => track.Id)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }
}
