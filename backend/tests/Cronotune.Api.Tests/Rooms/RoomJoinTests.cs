using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cronotune.Api.Tests.Auth;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Rooms;

// POST /api/rooms/{code}/join and GET /api/rooms/{code} (spec.md §6 Rooms): REST join is the only thing that
// creates a seat, and it creates it in memory.
public sealed class RoomJoinTests : IClassFixture<TestDatabase>, IDisposable
{
    private readonly TestDatabase _database;
    private readonly AuthApiFactory _factory;
    private readonly List<HttpClient> _clients = [];

    public RoomJoinTests(TestDatabase database)
    {
        _database = database;
        _factory = new AuthApiFactory { ConnectionString = database.ConnectionString };
    }

    public void Dispose()
    {
        _clients.ForEach(client => client.Dispose());
        _factory.Dispose();
    }

    // A signed-in guest: each one needs its own client because the bearer token is a default header.
    private sealed record Guest(HttpClient Client, string DisplayName);

    private async Task<Guest> NewGuestAsync()
    {
        var client = _factory.CreateClient();
        _clients.Add(client);
        var guest = await (await client.PostAsync("/api/auth/guest", content: null)).Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", guest.GetProperty("token").GetString());
        return new Guest(client, guest.GetProperty("displayName").GetString()!);
    }

    // A registered user, signed in through the real register and login endpoints.
    private async Task<Guest> NewRegisteredUserAsync()
    {
        var client = _factory.CreateClient();
        _clients.Add(client);
        var email = $"{Guid.NewGuid():N}@example.com";
        await client.PostAsJsonAsync("/api/auth/register", new { email, password = "Passw0rd-ok", displayName = "Ada" });
        var login = await (await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Passw0rd-ok" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        return new Guest(client, "Ada");
    }

    private async Task<Deck> AddDeckAsync()
    {
        var deck = new Deck
        {
            Name = "Playable deck",
            Region = Region.ES,
            SourcePlaylistId = Guid.NewGuid().ToString("N"),
            IsActive = true,
        };
        await using var context = _database.CreateDbContext();
        context.Decks.Add(deck);
        await context.SaveChangesAsync();
        return deck;
    }

    private static async Task<(string Code, Guid SessionId)> CreateRoomAsync(Guest creator, Guid deckId)
    {
        var body = await (await creator.Client.PostAsJsonAsync("/api/rooms", new { deckId, targetCards = 10 }))
            .Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("roomCode").GetString()!, body.GetProperty("sessionId").GetGuid());
    }

    [Fact]
    public async Task Join_WithAPreferredName_UsesItForANewSeatAndKeepsAnExistingSeatsName()
    {
        var creator = await NewGuestAsync();
        var (code, _) = await CreateRoomAsync(creator, (await AddDeckAsync()).Id);
        var first = await creator.Client.PostAsJsonAsync($"/api/rooms/{code}/join", new { displayName = "  DJ Ñandú 🎵  " });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var body = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("DJ Ñandú 🎵", Assert.Single(body.GetProperty("players").EnumerateArray()).GetProperty("displayName").GetString());
        var again = await creator.Client.PostAsJsonAsync($"/api/rooms/{code}/join", new { displayName = "Stale device preference" });
        var rejoined = await again.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(body.GetProperty("playerId").GetGuid(), rejoined.GetProperty("playerId").GetGuid());
        Assert.Equal("DJ Ñandú 🎵", Assert.Single(rejoined.GetProperty("players").EnumerateArray()).GetProperty("displayName").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("x")]
    [InlineData("123456789012345678901234567890123")]
    [InlineData("DJ\nName")]
    public async Task Join_WithAnInvalidPreferredName_DoesNotCreateASeat(string displayName)
    {
        var creator = await NewGuestAsync();
        var (code, _) = await CreateRoomAsync(creator, (await AddDeckAsync()).Id);
        var response = await creator.Client.PostAsJsonAsync($"/api/rooms/{code}/join", new { displayName });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var lobby = await creator.Client.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
        Assert.Empty(lobby.GetProperty("players").EnumerateArray());
    }

    [Fact]
    public async Task Join_SeatsTheCallerAndReturnsTheLobby()
    {
        var creator = await NewGuestAsync();
        var deck = await AddDeckAsync();
        var (code, sessionId) = await CreateRoomAsync(creator, deck.Id);

        var response = await creator.Client.PostAsync($"/api/rooms/{code}/join", content: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(sessionId, body.GetProperty("sessionId").GetGuid());
        var seat = Assert.Single(body.GetProperty("players").EnumerateArray());
        Assert.Equal(body.GetProperty("playerId").GetGuid(), seat.GetProperty("playerId").GetGuid());
        Assert.Equal(creator.DisplayName, seat.GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Join_ManyAtOnce_SeatsExactlyEightWithDistinctTurnOrders()
    {
        var creator = await NewGuestAsync();
        var guests = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => NewGuestAsync()));
        var deck = await AddDeckAsync();
        var (code, _) = await CreateRoomAsync(creator, deck.Id);

        var responses = await Task.WhenAll(guests.Select(guest =>
            Task.Run(() => guest.Client.PostAsync($"/api/rooms/{code}/join", content: null))));

        Assert.Equal(8, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
        Assert.Equal(4, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        Assert.True(_factory.Services.GetRequiredService<GameSessionRegistry>().TryGet(RoomCodeOf(code), out var live));
        var turnOrders = live!.Players.Select(player => player.TurnOrder).Order().ToArray();
        Assert.Equal(Enumerable.Range(0, 8), turnOrders);
    }

    [Fact]
    public async Task SoloRoom_AGuestCreatesIt_AndJoiningSeatsTheBotAfterThem()
    {
        var creator = await NewGuestAsync();
        var deck = await AddDeckAsync();
        var created = await creator.Client.PostAsJsonAsync("/api/rooms", new { deckId = deck.Id, solo = true });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var code = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("roomCode").GetString()!;

        var body = await (await creator.Client.PostAsync($"/api/rooms/{code}/join", content: null))
            .Content.ReadFromJsonAsync<JsonElement>();

        Assert.True(body.GetProperty("isSolo").GetBoolean());
        var players = body.GetProperty("players").EnumerateArray().ToList();
        Assert.Equal(2, players.Count);
        Assert.Equal(body.GetProperty("playerId").GetGuid(), players[0].GetProperty("playerId").GetGuid());
        Assert.False(players[0].GetProperty("isBot").GetBoolean());
        Assert.True(players[1].GetProperty("isBot").GetBoolean());
        Assert.Equal(GameSession.BotDisplayName, players[1].GetProperty("displayName").GetString());
        var lobby = await creator.Client.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
        Assert.True(lobby.GetProperty("isSolo").GetBoolean());
    }

    [Fact]
    public async Task SoloRoom_JoiningAsAnotherIdentity_IsRefusedWithAGameError_WhileTheCreatorKeepsTheirSeat()
    {
        var creator = await NewGuestAsync();
        var stranger = await NewGuestAsync();
        var deck = await AddDeckAsync();
        var code = (await (await creator.Client.PostAsJsonAsync("/api/rooms", new { deckId = deck.Id, solo = true }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("roomCode").GetString()!;
        var first = await (await creator.Client.PostAsync($"/api/rooms/{code}/join", content: null))
            .Content.ReadFromJsonAsync<JsonElement>();

        var refused = await stranger.Client.PostAsync($"/api/rooms/{code}/join", content: null);
        var again = await creator.Client.PostAsync($"/api/rooms/{code}/join", content: null);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(GameErrorCodes.SoloGame,
            (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(first.GetProperty("playerId").GetGuid(),
            (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("playerId").GetGuid());
    }

    private static RoomCode RoomCodeOf(string code)
    {
        Assert.True(RoomCode.TryParse(code, out var roomCode));
        return roomCode;
    }

    [Fact]
    public async Task Join_ListsPlayersInJoinOrder_EachSeatedDisconnectedAndNotReady()
    {
        var creator = await NewGuestAsync();
        var guest = await NewGuestAsync();
        var deck = await AddDeckAsync();
        var (code, _) = await CreateRoomAsync(creator, deck.Id);
        await creator.Client.PostAsync($"/api/rooms/{code}/join", content: null);

        var response = await guest.Client.PostAsync($"/api/rooms/{code}/join", content: null);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var players = body.GetProperty("players").EnumerateArray().ToList();
        Assert.Equal(2, players.Count);
        var mine = players[1];
        Assert.Equal(body.GetProperty("playerId").GetGuid(), mine.GetProperty("playerId").GetGuid());
        Assert.Equal(
            ["displayName", "isBot", "isConnected", "isReady", "playerId", "turnOrder"],
            mine.EnumerateObject().Select(property => property.Name).Order().ToArray());
        Assert.Equal((guest.DisplayName, 1, false, false),
            (mine.GetProperty("displayName").GetString(), mine.GetProperty("turnOrder").GetInt32(),
                mine.GetProperty("isConnected").GetBoolean(), mine.GetProperty("isReady").GetBoolean()));
        Assert.Equal(0, players[0].GetProperty("turnOrder").GetInt32());
    }

    [Fact]
    public async Task Join_TwiceWithTheSameIdentity_ReturnsTheSameSeat()
    {
        var creator = await NewGuestAsync();
        var guest = await NewGuestAsync();
        var deck = await AddDeckAsync();
        var (code, _) = await CreateRoomAsync(creator, deck.Id);

        var first = await (await guest.Client.PostAsync($"/api/rooms/{code}/join", content: null))
            .Content.ReadFromJsonAsync<JsonElement>();
        var second = await guest.Client.PostAsync($"/api/rooms/{code}/join", content: null);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var body = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(first.GetProperty("playerId").GetGuid(), body.GetProperty("playerId").GetGuid());
        Assert.Single(body.GetProperty("players").EnumerateArray());
    }

    [Fact]
    public async Task Join_TwiceAsARegisteredUser_ReturnsTheSameSeat()
    {
        var creator = await NewGuestAsync();
        var user = await NewRegisteredUserAsync();
        var deck = await AddDeckAsync();
        var (code, _) = await CreateRoomAsync(creator, deck.Id);

        var first = await (await user.Client.PostAsync($"/api/rooms/{code}/join", content: null))
            .Content.ReadFromJsonAsync<JsonElement>();
        var second = await (await user.Client.PostAsync($"/api/rooms/{code}/join", content: null))
            .Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(first.GetProperty("playerId").GetGuid(), second.GetProperty("playerId").GetGuid());
        Assert.Single(second.GetProperty("players").EnumerateArray());
    }

    [Fact]
    public async Task Join_NumbersSeatsInJoinOrder()
    {
        var creator = await NewGuestAsync();
        var deck = await AddDeckAsync();
        var (code, _) = await CreateRoomAsync(creator, deck.Id);
        JsonElement last = default;
        for (var i = 0; i < 3; i++)
        {
            var guest = await NewGuestAsync();
            last = await (await guest.Client.PostAsync($"/api/rooms/{code}/join", content: null))
                .Content.ReadFromJsonAsync<JsonElement>();
        }

        Assert.Equal([0, 1, 2],
            last.GetProperty("players").EnumerateArray().Select(player => player.GetProperty("turnOrder").GetInt32()).ToArray());
    }

    [Fact]
    public async Task TheHost_IsTheCreatorWhoeverJoinsFirst_AndIsReadyFromTheStart()
    {
        var creator = await NewGuestAsync();
        var stranger = await NewGuestAsync();
        var deck = await AddDeckAsync();
        var (code, _) = await CreateRoomAsync(creator, deck.Id);

        var strangerJoin = await (await stranger.Client.PostAsync($"/api/rooms/{code}/join", content: null))
            .Content.ReadFromJsonAsync<JsonElement>();
        var creatorJoin = await (await creator.Client.PostAsync($"/api/rooms/{code}/join", content: null))
            .Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(JsonValueKind.Null, strangerJoin.GetProperty("hostPlayerId").ValueKind);
        var creatorSeat = creatorJoin.GetProperty("playerId").GetGuid();
        Assert.Equal(creatorSeat, creatorJoin.GetProperty("hostPlayerId").GetGuid());
        var players = creatorJoin.GetProperty("players").EnumerateArray()
            .ToDictionary(player => player.GetProperty("playerId").GetGuid(), player => player.GetProperty("isReady").GetBoolean());
        Assert.True(players[creatorSeat]);
        Assert.False(players[strangerJoin.GetProperty("playerId").GetGuid()]);
    }

    [Fact]
    public async Task Join_AFullRoom_RejectsANewIdentityButNotAnExistingSeat()
    {
        var creator = await NewGuestAsync();
        var deck = await AddDeckAsync();
        var (code, _) = await CreateRoomAsync(creator, deck.Id);
        var seated = new List<Guest>();
        // Eight seats (spec.md §6), spelled out so changing the cap fails this test.
        for (var i = 0; i < 8; i++)
        {
            var guest = await NewGuestAsync();
            seated.Add(guest);
            Assert.Equal(HttpStatusCode.OK, (await guest.Client.PostAsync($"/api/rooms/{code}/join", content: null)).StatusCode);
        }

        var latecomer = await NewGuestAsync();

        Assert.Equal(HttpStatusCode.Conflict, (await latecomer.Client.PostAsync($"/api/rooms/{code}/join", content: null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await seated[0].Client.PostAsync($"/api/rooms/{code}/join", content: null)).StatusCode);
    }

    [Fact]
    public async Task Join_ARoomThatLeftTheLobby_RejectsANewIdentityButNotAnExistingSeat()
    {
        var creator = await NewGuestAsync();
        var seated = await NewGuestAsync();
        var deck = await AddDeckAsync();
        var (code, _) = await CreateRoomAsync(creator, deck.Id);
        await seated.Client.PostAsync($"/api/rooms/{code}/join", content: null);
        // Nothing can start a game yet (step 6.2), so move the live session out of the lobby directly.
        Assert.True(RoomCode.TryParse(code, out var roomCode));
        Assert.True(_factory.Services.GetRequiredService<GameSessionRegistry>().TryGet(roomCode, out var live));
        live!.Phase = GamePhase.BetweenTurns;

        var latecomer = await NewGuestAsync();

        Assert.Equal(HttpStatusCode.Conflict, (await latecomer.Client.PostAsync($"/api/rooms/{code}/join", content: null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await seated.Client.PostAsync($"/api/rooms/{code}/join", content: null)).StatusCode);
    }

    [Fact]
    public async Task Join_WritesNoSeatToThePostgresAuditTrail()
    {
        var creator = await NewGuestAsync();
        var deck = await AddDeckAsync();
        var (code, sessionId) = await CreateRoomAsync(creator, deck.Id);

        await creator.Client.PostAsync($"/api/rooms/{code}/join", content: null);

        // Lobby seats live in memory; the game_players rows are written at StartGame (spec.md §4.3).
        await using var context = _database.CreateDbContext();
        Assert.False(await context.GamePlayers.AnyAsync(player => player.SessionId == sessionId));
    }

    [Fact]
    public async Task Lobby_ReturnsTheRoomToACallerWhoHasNotJoined()
    {
        var creator = await NewGuestAsync();
        var onlooker = await NewGuestAsync();
        var deck = await AddDeckAsync();
        var (code, sessionId) = await CreateRoomAsync(creator, deck.Id);
        var seat = await (await creator.Client.PostAsync($"/api/rooms/{code}/join", content: null))
            .Content.ReadFromJsonAsync<JsonElement>();

        var response = await onlooker.Client.GetAsync($"/api/rooms/{code}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            ["audioMode", "deck", "hostPlayerId", "isSolo", "players", "roomCode", "sessionId", "status", "targetCards",
                "turnDurationSeconds"],
            body.EnumerateObject().Select(property => property.Name).Order().ToArray());
        Assert.Equal((code, sessionId, "Lobby", 10),
            (body.GetProperty("roomCode").GetString(), body.GetProperty("sessionId").GetGuid(),
                body.GetProperty("status").GetString(), body.GetProperty("targetCards").GetInt32()));
        var deckBody = body.GetProperty("deck");
        Assert.Equal(["id", "name", "region"], deckBody.EnumerateObject().Select(property => property.Name).Order().ToArray());
        Assert.Equal((deck.Id, "Playable deck", "ES"),
            (deckBody.GetProperty("id").GetGuid(), deckBody.GetProperty("name").GetString(), deckBody.GetProperty("region").GetString()));
        Assert.Equal(seat.GetProperty("playerId").GetGuid(), body.GetProperty("hostPlayerId").GetGuid());
        Assert.Equal(seat.GetProperty("playerId").GetGuid(),
            Assert.Single(body.GetProperty("players").EnumerateArray()).GetProperty("playerId").GetGuid());
    }

    [Theory]
    [InlineData("InProgress", GamePhase.BetweenTurns)]
    [InlineData("InProgress", GamePhase.AwaitingPlacement)]
    [InlineData("Finished", GamePhase.Ended)]
    public async Task Lobby_ReportsTheStatusAsTheAuditTrailNamesIt(string status, GamePhase phase)
    {
        var creator = await NewGuestAsync();
        var deck = await AddDeckAsync();
        var (code, _) = await CreateRoomAsync(creator, deck.Id);
        Assert.True(RoomCode.TryParse(code, out var roomCode));
        Assert.True(_factory.Services.GetRequiredService<GameSessionRegistry>().TryGet(roomCode, out var live));
        live!.Phase = phase;

        var body = await creator.Client.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");

        Assert.Equal(status, body.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("ABCDEF")]
    [InlineData("nonsense")]
    public async Task Lobby_AnUnknownOrMalformedCode_ReturnsNotFound(string code)
    {
        var guest = await NewGuestAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await guest.Client.GetAsync($"/api/rooms/{code}")).StatusCode);
    }

    [Theory]
    [InlineData("ABCDEF")]
    [InlineData("nonsense")]
    [InlineData("0O1I23")]
    public async Task Join_AnUnknownOrMalformedCode_ReturnsNotFound(string code)
    {
        var guest = await NewGuestAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await guest.Client.PostAsync($"/api/rooms/{code}/join", content: null)).StatusCode);
    }

    [Fact]
    public async Task Join_WithoutAToken_ReturnsUnauthorized()
    {
        var client = _factory.CreateClient();
        _clients.Add(client);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/rooms/ABCDEF/join", content: null)).StatusCode);
    }
}
