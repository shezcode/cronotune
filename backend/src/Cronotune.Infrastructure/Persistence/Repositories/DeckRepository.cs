using Cronotune.Application.Abstractions;
using Cronotune.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Cronotune.Infrastructure.Persistence.Repositories;

internal sealed class DeckRepository(CronotuneDbContext context) : IDeckRepository
{
    public async Task<IReadOnlyList<Deck>> GetActiveDecksAsync(CancellationToken cancellationToken = default) =>
        await context.Decks.AsNoTracking()
            .Where(deck => deck.IsActive)
            .OrderBy(deck => deck.Name)
            .ThenBy(deck => deck.Id)
            .ToListAsync(cancellationToken);

    public Task<Deck?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.Decks.AsNoTracking().SingleOrDefaultAsync(deck => deck.Id == id, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, int>> CountPlayableTracksAsync(
        IReadOnlyCollection<Guid> deckIds, CancellationToken cancellationToken = default)
    {
        var counts = await context.DeckTracks.AsNoTracking()
            .Where(link => deckIds.Contains(link.DeckId))
            .Join(context.Tracks, link => link.TrackId, track => track.Id, (link, track) => new { link.DeckId, track.DeezerId })
            .Where(row => row.DeezerId != null)
            .GroupBy(row => row.DeckId)
            .Select(group => new { DeckId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.DeckId, row => row.Count, cancellationToken);
        return deckIds.Distinct().ToDictionary(id => id, id => counts.GetValueOrDefault(id));
    }

    public async Task<IReadOnlyList<Track>> GetPlayableTracksAsync(Guid deckId, CancellationToken cancellationToken = default) =>
        await context.DeckTracks.AsNoTracking()
            .Where(link => link.DeckId == deckId)
            .Join(context.Tracks, link => link.TrackId, track => track.Id, (_, track) => track)
            .Where(track => track.DeezerId != null)
            .ToListAsync(cancellationToken);

    // One SaveChanges, so the deck and its links change together or not at all.
    public async Task<Deck> UpsertAsync(Deck deck, IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken = default)
    {
        var stored = await context.Decks.SingleOrDefaultAsync(existing => existing.SourcePlaylistId == deck.SourcePlaylistId, cancellationToken);
        List<DeckTrack> links = [];
        if (stored is null)
        {
            context.Decks.Add(deck);
            stored = deck;
        }
        else
        {
            stored.Name = deck.Name;
            stored.Region = deck.Region;
            stored.IsActive = deck.IsActive;
            links = await context.DeckTracks.Where(link => link.DeckId == stored.Id).ToListAsync(cancellationToken);
        }

        var wanted = trackIds.ToHashSet();
        context.DeckTracks.RemoveRange(links.Where(link => !wanted.Contains(link.TrackId)));
        context.DeckTracks.AddRange(wanted.Except(links.Select(link => link.TrackId))
            .Select(trackId => new DeckTrack { DeckId = stored.Id, TrackId = trackId }));
        await context.SaveChangesAsync(cancellationToken);
        return stored;
    }
}
