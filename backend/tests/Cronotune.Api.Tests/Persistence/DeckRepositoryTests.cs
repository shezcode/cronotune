using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Abstractions;
using Cronotune.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Persistence;

public class DeckRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task GetActiveDecks_ReturnsOnlyActiveDecks_ByName()
    {
        var spanish = await AddDeckAsync("Cronotune Español", isActive: true);
        var draft = await AddDeckAsync("A draft deck below the threshold", isActive: false);
        var english = await AddDeckAsync("Cronotune Original", isActive: true);

        var active = await UsingRepositoryAsync(decks => decks.GetActiveDecksAsync());

        Assert.All(active, deck => Assert.True(deck.IsActive));
        Assert.DoesNotContain(active, deck => deck.Id == draft.Id);
        Assert.Equal([spanish.Id, english.Id], active.Select(deck => deck.Id).Where(id => id == spanish.Id || id == english.Id));
    }

    [Fact]
    public async Task GetById_ReturnsTheDeckEvenWhenInactive()
    {
        var inactive = await AddDeckAsync("Not playable yet", isActive: false);

        var found = await UsingRepositoryAsync(decks => decks.GetByIdAsync(inactive.Id));

        Assert.NotNull(found);
        Assert.Equal(("Not playable yet", Region.ES, false), (found.Name, found.Region, found.IsActive));
    }

    [Fact]
    public async Task GetById_OfAnUnknownDeck_ReturnsNull()
    {
        var found = await UsingRepositoryAsync(decks => decks.GetByIdAsync(Guid.NewGuid()));

        Assert.Null(found);
    }

    [Fact]
    public async Task Upsert_OfAKnownPlaylist_RefreshesTheSameDeckAndReplacesItsTracks()
    {
        var (first, second, third) = (await AddTrackAsync("upsert-a"), await AddTrackAsync("upsert-b"), await AddTrackAsync("upsert-c"));
        var created = await UsingRepositoryAsync(decks => decks.UpsertAsync(
            new Deck { Name = "Draft name", Region = Region.EN, SourcePlaylistId = "pl-upsert", IsActive = false }, [first, second]));

        var refreshed = await UsingRepositoryAsync(decks => decks.UpsertAsync(
            new Deck { Name = "Cronotune Original", Region = Region.ES, SourcePlaylistId = "pl-upsert", IsActive = true }, [second, third]));

        Assert.Equal(created.Id, refreshed.Id);
        await using var context = database.CreateDbContext();
        var stored = await context.Decks.SingleAsync(deck => deck.SourcePlaylistId == "pl-upsert");
        Assert.Equal(("Cronotune Original", Region.ES, true), (stored.Name, stored.Region, stored.IsActive));
        var linked = await context.DeckTracks.Where(link => link.DeckId == stored.Id).Select(link => link.TrackId).ToListAsync();
        Assert.Equal(new[] { second, third }.Order(), linked.Order());
    }

    [Fact]
    public async Task CountPlayableTracks_CountsOnlyTracksWithADeezerId_PerDeck()
    {
        var playable = await AddTrackAsync("count-a", deezerId: 1);
        var alsoPlayable = await AddTrackAsync("count-b", deezerId: 2);
        var unplayable = await AddTrackAsync("count-c", deezerId: null);
        var mixed = await UsingRepositoryAsync(decks => decks.UpsertAsync(
            new Deck { Name = "Mixed", Region = Region.ES, SourcePlaylistId = "pl-count-mixed", IsActive = true }, [playable, alsoPlayable, unplayable]));
        var empty = await AddDeckAsync("Empty", isActive: true);

        var counts = await UsingRepositoryAsync(decks => decks.CountPlayableTracksAsync([mixed.Id, empty.Id]));

        Assert.Equal(2, counts[mixed.Id]);
        Assert.Equal(0, counts[empty.Id]);
    }

    [Fact]
    public async Task GetPlayableTracks_ReturnsOnlyThisDecksTracksWithADeezerId()
    {
        var playable = await AddTrackAsync("tracks-a", deezerId: 11);
        var alsoPlayable = await AddTrackAsync("tracks-b", deezerId: 12);
        var unplayable = await AddTrackAsync("tracks-c", deezerId: null);
        var elsewhere = await AddTrackAsync("tracks-d", deezerId: 13);
        var deck = await UsingRepositoryAsync(decks => decks.UpsertAsync(
            new Deck { Name = "Tracks", Region = Region.ES, SourcePlaylistId = "pl-tracks", IsActive = true }, [playable, alsoPlayable, unplayable]));
        await UsingRepositoryAsync(decks => decks.UpsertAsync(
            new Deck { Name = "Other", Region = Region.ES, SourcePlaylistId = "pl-tracks-other", IsActive = true }, [elsewhere]));

        var tracks = await UsingRepositoryAsync(decks => decks.GetPlayableTracksAsync(deck.Id));

        Assert.Equal(new[] { playable, alsoPlayable }.Order(), tracks.Select(track => track.Id).Order());
        Assert.All(tracks, track => Assert.True(track.IsPlayable()));
    }

    [Fact]
    public async Task SourcePlaylistId_IsUnique()
    {
        await AddDeckAsync("First", isActive: false, sourcePlaylistId: "pl-twice");

        await Assert.ThrowsAsync<DbUpdateException>(() => AddDeckAsync("Second", isActive: false, sourcePlaylistId: "pl-twice"));
    }

    private async Task<Guid> AddTrackAsync(string spotifyId, long? deezerId = null)
    {
        var track = new Track { SpotifyId = spotifyId, DeezerId = deezerId, Title = spotifyId, Artist = "Artist", ReleaseYear = 2000, YearSource = YearSource.Deezer };
        await using var context = database.CreateDbContext();
        context.Tracks.Add(track);
        await context.SaveChangesAsync();
        return track.Id;
    }

    private async Task<Deck> AddDeckAsync(string name, bool isActive, string? sourcePlaylistId = null)
    {
        var deck = new Deck { Name = name, Region = Region.ES, SourcePlaylistId = sourcePlaylistId ?? Guid.NewGuid().ToString("N"), IsActive = isActive };
        await using var context = database.CreateDbContext();
        context.Decks.Add(deck);
        await context.SaveChangesAsync();
        return deck;
    }

    private async Task<T> UsingRepositoryAsync<T>(Func<IDeckRepository, Task<T>> action)
    {
        await using var services = database.CreateServices();
        await using var scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IDeckRepository>());
    }
}
