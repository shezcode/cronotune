using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cronotune.Api.Tests.Auth;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;
using Cronotune.Infrastructure.Persistence.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Rooms;

// POST /api/rooms (spec.md §4.3, §6).
public sealed class RoomCreationTests : IClassFixture<TestDatabase>, IDisposable
{
    private readonly TestDatabase _database;
    private readonly AuthApiFactory _factory;
    private readonly HttpClient _client;

    public RoomCreationTests(TestDatabase database)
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

    private async Task<Deck> AddDeckAsync(bool isActive = true)
    {
        var deck = new Deck
        {
            Name = isActive ? "Playable deck" : "Draft deck",
            Region = Region.ES,
            SourcePlaylistId = Guid.NewGuid().ToString("N"),
            IsActive = isActive,
        };
        await using var context = _database.CreateDbContext();
        context.Decks.Add(deck);
        await context.SaveChangesAsync();
        return deck;
    }

    [Fact]
    public async Task WithoutAToken_ReturnsUnauthorized()
    {
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.PostAsJsonAsync("/api/rooms", new { deckId = Guid.NewGuid(), targetCards = 10 })).StatusCode);
    }

    [Fact]
    public async Task Create_ReturnsAndStoresAUniqueRoomInTheLobby()
    {
        await AuthorizeAsync();
        var deck = await AddDeckAsync();

        var response = await _client.PostAsJsonAsync("/api/rooms", new { deckId = deck.Id, targetCards = 12 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = body.GetProperty("sessionId").GetGuid();
        var codeText = body.GetProperty("roomCode").GetString();
        Assert.True(RoomCode.TryParse(codeText, out var code));

        var registry = _factory.Services.GetRequiredService<GameSessionRegistry>();
        Assert.True(registry.TryGet(code, out var live));
        Assert.Equal((sessionId, deck.Id, 12), (live!.Id, live.DeckId, live.TargetCards));

        await using var context = _database.CreateDbContext();
        var stored = await context.GameSessions.SingleAsync(session => session.Id == sessionId);
        Assert.Equal((codeText, deck.Id, 12, GameStatus.Lobby),
            (stored.RoomCode, stored.DeckId, stored.TargetCards, stored.Status));
        Assert.NotEqual(default, stored.CreatedAt);
    }

    [Fact]
    public async Task Create_WithoutTargetCards_UsesTen()
    {
        await AuthorizeAsync();
        var deck = await AddDeckAsync();

        var response = await _client.PostAsJsonAsync("/api/rooms", new { deckId = deck.Id });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        await using var context = _database.CreateDbContext();
        Assert.Equal(10, await context.GameSessions
            .Where(session => session.Id == body.GetProperty("sessionId").GetGuid())
            .Select(session => session.TargetCards)
            .SingleAsync());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(20)]
    public async Task Create_WithAnyTargetCardsFromTwoToTwenty_KeepsIt(int targetCards)
    {
        await AuthorizeAsync();
        var deck = await AddDeckAsync();

        var response = await _client.PostAsJsonAsync("/api/rooms", new { deckId = deck.Id, targetCards });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        await using var context = _database.CreateDbContext();
        Assert.Equal(targetCards, await context.GameSessions
            .Where(session => session.Id == body.GetProperty("sessionId").GetGuid())
            .Select(session => session.TargetCards)
            .SingleAsync());
    }

    [Fact]
    public async Task Create_ManyRooms_GivesEachAUniqueValidCodeAndSessionId()
    {
        await AuthorizeAsync();
        var deck = await AddDeckAsync();
        var rooms = new List<(string Code, Guid Id)>();

        for (var i = 0; i < 25; i++)
        {
            var response = await _client.PostAsJsonAsync("/api/rooms", new { deckId = deck.Id, targetCards = 10 });
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            rooms.Add((body.GetProperty("roomCode").GetString()!, body.GetProperty("sessionId").GetGuid()));
        }

        Assert.Equal(rooms.Count, rooms.Select(room => room.Code).Distinct().Count());
        Assert.Equal(rooms.Count, rooms.Select(room => room.Id).Distinct().Count());
        Assert.All(rooms, room => Assert.True(RoomCode.TryParse(room.Code, out _)));
    }

    [Fact]
    public async Task Create_WithoutADeck_UsesTheFirstActiveEnglishDeckByName()
    {
        await AuthorizeAsync();
        await AddDeckAsync();
        await using var context = _database.CreateDbContext();
        var decks = new[] { "B English", "A English", "A Draft English" }.Select(name => new Deck
        {
            Name = name,
            Region = Region.EN,
            SourcePlaylistId = Guid.NewGuid().ToString("N"),
            IsActive = name != "A Draft English",
        }).ToList();
        context.Decks.AddRange(decks);
        await context.SaveChangesAsync();
        var expected = await context.Decks
            .Where(deck => deck.IsActive && deck.Region == Region.EN)
            .OrderBy(deck => deck.Name).Select(deck => deck.Id).FirstAsync();

        var response = await _client.PostAsJsonAsync("/api/rooms", new { targetCards = 10 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(expected, await context.GameSessions
            .Where(session => session.Id == body.GetProperty("sessionId").GetGuid())
            .Select(session => session.DeckId)
            .SingleAsync());
    }

    [Fact]
    public async Task Create_WithAnUnknownOrInactiveDeck_ReturnsNotFound()
    {
        await AuthorizeAsync();
        var inactive = await AddDeckAsync(isActive: false);

        Assert.Equal(HttpStatusCode.NotFound,
            (await _client.PostAsJsonAsync("/api/rooms", new { deckId = Guid.NewGuid(), targetCards = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _client.PostAsJsonAsync("/api/rooms", new { deckId = inactive.Id, targetCards = 10 })).StatusCode);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(21)]
    public async Task Create_WithTargetCardsOutsideTwoToTwenty_ReturnsBadRequest(int targetCards)
    {
        await AuthorizeAsync();
        var deck = await AddDeckAsync();

        var response = await _client.PostAsJsonAsync("/api/rooms", new { deckId = deck.Id, targetCards });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
