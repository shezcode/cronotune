using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cronotune.Api.Tests.Auth;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Domain.Entities;
using Cronotune.Infrastructure.Persistence;

namespace Cronotune.Api.Tests.Decks;

// GET /api/decks and /api/decks/{id} (spec.md §6 Decks): never a track listing, that is the answer key.
public sealed class DecksApiTests : IClassFixture<TestDatabase>, IDisposable
{
    private readonly TestDatabase _database;
    private readonly AuthApiFactory _factory;
    private readonly HttpClient _client;

    public DecksApiTests(TestDatabase database)
    {
        _database = database;
        _factory = new AuthApiFactory { ConnectionString = database.ConnectionString };
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task AuthorizeAsync()
    {
        var guest = await (await _client.PostAsync("/api/auth/guest", content: null)).Content.ReadFromJsonAsync<JsonElement>();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", guest.GetProperty("token").GetString());
    }

    // Two playable tracks and one without a Deezer id.
    private async Task<Deck> AddDeckAsync(string name, bool isActive)
    {
        var suffix = Guid.NewGuid().ToString("N");
        var deck = new Deck { Name = name, Region = Region.ES, SourcePlaylistId = suffix, IsActive = isActive };
        await using var context = _database.CreateDbContext();
        Track[] tracks =
        [
            new() { SpotifyId = $"a{suffix}", DeezerId = 1, Title = "Secret title", Artist = "Secret artist", ReleaseYear = 1999, YearSource = YearSource.Deezer },
            new() { SpotifyId = $"b{suffix}", DeezerId = 2, Title = "Another", Artist = "Another", ReleaseYear = 2001, YearSource = YearSource.Deezer },
            new() { SpotifyId = $"c{suffix}", DeezerId = null, Title = "Unplayable", Artist = "Nobody", ReleaseYear = 2003, YearSource = YearSource.Spotify },
        ];
        context.Decks.Add(deck);
        context.Tracks.AddRange(tracks);
        await context.SaveChangesAsync();
        context.DeckTracks.AddRange(tracks.Select(track => new DeckTrack { DeckId = deck.Id, TrackId = track.Id }));
        await context.SaveChangesAsync();
        return deck;
    }

    [Fact]
    public async Task WithoutAToken_ReturnsUnauthorized()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/decks")).StatusCode);
    }

    [Fact]
    public async Task List_ReturnsOnlyActiveDecks_WithThePlayableTrackCount()
    {
        await AuthorizeAsync();
        var active = await AddDeckAsync("Listed deck", isActive: true);
        var draft = await AddDeckAsync("Draft deck", isActive: false);

        var decks = await _client.GetFromJsonAsync<JsonElement>("/api/decks");

        var listed = decks.EnumerateArray().Single(deck => deck.GetProperty("id").GetGuid() == active.Id);
        Assert.Equal("Listed deck", listed.GetProperty("name").GetString());
        Assert.Equal("ES", listed.GetProperty("region").GetString());
        Assert.Equal(2, listed.GetProperty("trackCount").GetInt32());
        Assert.DoesNotContain(decks.EnumerateArray(), deck => deck.GetProperty("id").GetGuid() == draft.Id);
    }

    [Fact]
    public async Task Responses_NeverIncludeTrackDetails()
    {
        await AuthorizeAsync();
        var deck = await AddDeckAsync("Answer key", isActive: true);

        var list = await (await _client.GetAsync("/api/decks")).Content.ReadAsStringAsync();
        var one = await _client.GetFromJsonAsync<JsonElement>($"/api/decks/{deck.Id}");

        Assert.DoesNotContain("Secret", list);
        Assert.Equal(["id", "name", "region", "trackCount"], one.EnumerateObject().Select(property => property.Name).Order());
    }

    [Fact]
    public async Task Get_ReturnsTheDeck()
    {
        await AuthorizeAsync();
        var deck = await AddDeckAsync("One deck", isActive: true);

        var one = await _client.GetFromJsonAsync<JsonElement>($"/api/decks/{deck.Id}");

        Assert.Equal(deck.Id, one.GetProperty("id").GetGuid());
        Assert.Equal(2, one.GetProperty("trackCount").GetInt32());
    }

    [Fact]
    public async Task Get_OfAnUnknownOrInactiveDeck_ReturnsNotFound()
    {
        await AuthorizeAsync();
        var draft = await AddDeckAsync("Not playable yet", isActive: false);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/decks/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/decks/{draft.Id}")).StatusCode);
    }
}
