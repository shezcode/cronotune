using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cronotune.Api.BackgroundServices;
using Cronotune.Api.Tests.Auth;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Abstractions;
using Cronotune.Application.Auth;
using Cronotune.Application.Game;
using Cronotune.Domain.ValueObjects;
using Cronotune.Domain.Entities;
using Cronotune.Infrastructure.Persistence;
using Cronotune.Infrastructure.Persistence.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

// The lobby over /hubs/game (spec.md §7.1, §7.2): real HubConnections against the TestServer, seats from REST join.
public sealed partial class GameHubTests : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private readonly ManualTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly PreviewHttpHandler _previewHttp = new();
    private readonly TestDatabase _database;
    private AuthApiFactory? _factoryInstance;
    private int? _devModeStartingTokens;
    private Func<IGameResultRepository, IGameResultRepository>? _wrapGameResults;
    private readonly List<IDisposable> _disposables = [];
    private readonly List<HubClient> _hubClients = [];

    public GameHubTests(TestDatabase database)
    {
        _database = database;
    }

    // Built on first use, so a test can turn dev mode on before anything boots the API.
    private AuthApiFactory _factory => _factoryInstance ??= new AuthApiFactory
    {
        ConnectionString = _database.ConnectionString, Time = _time, PreviewHandler = () => _previewHttp,
        DisableBackgroundServices = true, DevModeStartingTokens = _devModeStartingTokens, WrapGameResults = _wrapGameResults,
    };

    private void UseDevMode(int startingTokens)
    {
        Assert.Null(_factoryInstance);
        _devModeStartingTokens = startingTokens;
    }

    private void WrapGameResults(Func<IGameResultRepository, IGameResultRepository> wrapper)
    {
        Assert.Null(_factoryInstance);
        _wrapGameResults = wrapper;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var client in _hubClients)
        {
            await client.DisposeAsync();
        }

        _disposables.ForEach(disposable => disposable.Dispose());
        if (_factoryInstance is not null)
        {
            await _factoryInstance.DisposeAsync();
        }
    }

    // A guest with a JWT from IJwtTokenService and an HTTP client that sends it.
    private sealed record Guest(string Token, HttpClient Http, string DisplayName);

    private Guest NewGuest(string displayName)
    {
        var token = _factory.Services.GetRequiredService<IJwtTokenService>().IssueGuestToken(Guid.NewGuid(), displayName);
        var http = _factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        _disposables.Add(http);
        return new Guest(token, http, displayName);
    }

    private async Task<HubClient> ConnectAsync(Guest guest)
    {
        var client = await HubClient.ConnectAsync(_factory.Server, guest.Token);
        _hubClients.Add(client);
        return client;
    }

    // A deck with this many playable tracks, written straight to the catalogue tables.
    private async Task<Guid> AddDeckAsync(int playableTracks, string? trackTitle = null)
    {
        var deck = new Deck { Name = "Hub deck", Region = Region.ES, SourcePlaylistId = Guid.NewGuid().ToString("N"), IsActive = true };
        var tracks = Enumerable.Range(0, playableTracks).Select(index => new Track
        {
            SpotifyId = Guid.NewGuid().ToString("N"),
            DeezerId = Random.Shared.NextInt64(1, long.MaxValue),
            Title = trackTitle ?? $"Song {index}",
            Artist = "Artist",
            ReleaseYear = 1960 + index,
            YearSource = YearSource.Deezer,
        }).ToList();
        await using var context = _database.CreateDbContext();
        context.Decks.Add(deck);
        context.Tracks.AddRange(tracks);
        await context.SaveChangesAsync();
        context.DeckTracks.AddRange(tracks.Select(track => new DeckTrack { DeckId = deck.Id, TrackId = track.Id }));
        await context.SaveChangesAsync();
        return deck.Id;
    }

    private static async Task<(string Code, Guid SessionId)> CreateRoomAsync(Guest host, Guid deckId)
    {
        var body = await (await host.Http.PostAsJsonAsync("/api/rooms", new { deckId, targetCards = 10 }))
            .Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("roomCode").GetString()!, body.GetProperty("sessionId").GetGuid());
    }

    // REST join, which creates the seat; returns its playerId.
    private static async Task<Guid> SeatAsync(Guest guest, string code)
    {
        var response = await guest.Http.PostAsync($"/api/rooms/{code}/join", content: null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("playerId").GetGuid();
    }

    private sealed record Player(Guest Guest, Guid PlayerId, HubClient Hub);

    // Seated over REST, then attached over the hub.
    private async Task<Player> JoinAsync(string code, string displayName)
    {
        var guest = NewGuest(displayName);
        var playerId = await SeatAsync(guest, code);
        var hub = await ConnectAsync(guest);
        await hub.InvokeAsync("JoinRoom", new { roomCode = code });
        await hub.WaitForAsync("PlayerJoined", payload => payload.GetProperty("playerId").GetGuid() == playerId);
        return new Player(guest, playerId, hub);
    }

    private static Func<JsonElement, bool> About(Guid playerId) =>
        payload => payload.GetProperty("playerId").GetGuid() == playerId;

    // A host and a guest in one room, both attached.
    private async Task<(string Code, Guid SessionId, Player Host, Player Guest)> LobbyAsync(
        int playableTracks = 20, string? trackTitle = null, Guest? hostIdentity = null)
    {
        var hostGuest = hostIdentity ?? NewGuest("Host");
        var (code, sessionId) = await CreateRoomAsync(hostGuest, await AddDeckAsync(playableTracks, trackTitle));
        var hostId = await SeatAsync(hostGuest, code);
        var hostHub = await ConnectAsync(hostGuest);
        await hostHub.InvokeAsync("JoinRoom", new { roomCode = code });
        await hostHub.WaitForAsync("PlayerJoined", About(hostId));
        var guest = await JoinAsync(code, "Guest");
        return (code, sessionId, new Player(hostGuest, hostId, hostHub), guest);
    }

    [Fact]
    public async Task Connecting_WithoutAToken_IsRefused()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => HubClient.ConnectAsync(_factory.Server, token: ""));
    }

    [Fact]
    public async Task JoinRoom_TellsEveryConnectedClient()
    {
        var (code, _, host, _) = await LobbyAsync();

        var late = await JoinAsync(code, "Late");

        var seen = await host.Hub.WaitForAsync("PlayerJoined", About(late.PlayerId));
        Assert.Equal("Late", seen.GetProperty("displayName").GetString());
        Assert.Equal(2, seen.GetProperty("turnOrder").GetInt32());
        Assert.Equal(["displayName", "playerId", "turnOrder"], seen.EnumerateObject().Select(property => property.Name).Order());
        var connected = await host.Hub.WaitForAsync("PlayerConnectionChanged", About(late.PlayerId));
        Assert.True(connected.GetProperty("isConnected").GetBoolean());
    }

    [Fact]
    public async Task JoinRoom_WithoutARestSeat_IsNoSuchSeat()
    {
        var (code, _, _, _) = await LobbyAsync();
        var stranger = await ConnectAsync(NewGuest("Stranger"));

        await stranger.InvokeAsync("JoinRoom", new { roomCode = code });

        await stranger.WaitForErrorAsync("NoSuchSeat");
    }

    [Fact]
    public async Task HubMethods_BeforeJoinRoom_AreNoSuchSeat()
    {
        var hub = await ConnectAsync(NewGuest("Nobody"));

        await hub.InvokeAsync("SetReady", new { ready = true });

        await hub.WaitForErrorAsync("NoSuchSeat");
    }

    [Fact]
    public async Task SetReady_TellsTheRoom()
    {
        var (_, _, host, guest) = await LobbyAsync();

        await guest.Hub.InvokeAsync("SetReady", new { ready = true });

        var changed = await host.Hub.WaitForAsync("PlayerReadyChanged", About(guest.PlayerId));
        Assert.True(changed.GetProperty("ready").GetBoolean());
    }

    [Fact]
    public async Task LeaveRoom_TellsTheRoom()
    {
        var (_, _, host, guest) = await LobbyAsync();

        await guest.Hub.InvokeAsync("LeaveRoom");

        await host.Hub.WaitForAsync("PlayerLeft", About(guest.PlayerId));
    }

    [Fact]
    public async Task IdleLobbyRemoval_NotifiesEveryConnectedClient()
    {
        var (code, _, host, guest) = await LobbyAsync();
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();

        _time.Advance(DeadlineDecision.LobbyIdleTimeout + TimeSpan.FromSeconds(1));
        await scanner.ScanOnceAsync();

        await host.Hub.WaitForAsync("RoomClosed");
        await guest.Hub.WaitForAsync("RoomClosed");
        Assert.Equal(404, (int)(await host.Guest.Http.GetAsync($"/api/rooms/{code}")).StatusCode);
    }

    [Fact]
    public async Task ClosingTheConnection_InTheLobby_KeepsTheSeatUntilTheGraceWindowExpires()
    {
        var (code, _, host, guest) = await LobbyAsync();

        await guest.Hub.DisposeAsync();

        await host.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(guest.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());
        var lobby = await host.Guest.Http.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
        Assert.Contains(lobby.GetProperty("players").EnumerateArray().ToList(), player => About(guest.PlayerId)(player));
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        _time.Advance(DeadlineDecision.ReconnectGraceWindow - TimeSpan.FromSeconds(1));
        await scanner.ScanOnceAsync();
        Assert.False(host.Hub.HasReceived("PlayerLeft"));
        _time.Advance(TimeSpan.FromSeconds(1));
        await scanner.ScanOnceAsync();
        await host.Hub.WaitForAsync("PlayerLeft", About(guest.PlayerId));
    }

    [Fact]
    public async Task JoinRoom_InTheLobby_SendsTheCallerTheLobbyState()
    {
        var (code, _, host, guest) = await LobbyAsync();
        await guest.Hub.DisposeAsync();
        await host.Hub.InvokeAsync("SetAudioMode", new { mode = "ActivePlayerOnly" });
        await host.Hub.WaitForAsync("AudioModeChanged");
        var returning = await ConnectAsync(guest.Guest);

        await returning.InvokeAsync("JoinRoom", new { roomCode = code });

        var state = await returning.WaitForAsync("GameState");
        var room = await host.Guest.Http.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
        Assert.Equal(room.GetProperty("deck").GetProperty("id").GetGuid(), state.GetProperty("deckId").GetGuid());
        Assert.Equal("ActivePlayerOnly", state.GetProperty("audioMode").GetString());
        Assert.Equal(host.PlayerId, state.GetProperty("hostPlayerId").GetGuid());
        Assert.Equal(new[] { host.PlayerId, guest.PlayerId },
            state.GetProperty("players").EnumerateArray().Select(player => player.GetProperty("playerId").GetGuid()));
        Assert.Empty(state.GetProperty("timelines").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("currentRound").ValueKind);
    }

    [Fact]
    public async Task StartGame_ByANonHost_IsNotHost()
    {
        var (_, _, _, guest) = await LobbyAsync();

        await guest.Hub.InvokeAsync("StartGame");

        await guest.Hub.WaitForErrorAsync("NotHost");
    }

    [Fact]
    public async Task StartGame_Alone_IsNotEnoughPlayers()
    {
        var hostGuest = NewGuest("Host");
        var (code, _) = await CreateRoomAsync(hostGuest, await AddDeckAsync(20));
        await SeatAsync(hostGuest, code);
        var host = await ConnectAsync(hostGuest);
        await host.InvokeAsync("JoinRoom", new { roomCode = code });

        await host.InvokeAsync("StartGame");

        await host.WaitForErrorAsync("NotEnoughPlayers");
    }

    [Fact]
    public async Task StartGame_BeforeEveryoneIsReady_IsPlayersNotReady()
    {
        var (_, _, host, _) = await LobbyAsync();

        await host.Hub.InvokeAsync("StartGame");

        await host.Hub.WaitForErrorAsync("PlayersNotReady");
    }

    [Fact]
    public async Task StartGame_WithTooSmallADeck_IsDeckTooSmall()
    {
        var (_, _, host, guest) = await LobbyAsync(playableTracks: 11);
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.WaitForAsync("PlayerReadyChanged", About(guest.PlayerId));

        await host.Hub.InvokeAsync("StartGame");

        await host.Hub.WaitForErrorAsync("DeckTooSmall");
    }

    [Fact]
    public async Task StartGame_WhenEveryoneIsReady_StartsForEveryClientAndWritesTheSeats()
    {
        var (_, sessionId, host, guest) = await LobbyAsync();
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.WaitForAsync("PlayerReadyChanged", About(guest.PlayerId));

        await host.Hub.InvokeAsync("StartGame");

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var started = await hub.WaitForAsync("GameStarted");
            Assert.Equal(host.PlayerId, started.GetProperty("hostPlayerId").GetGuid());
            Assert.Equal([host.PlayerId, guest.PlayerId], started.GetProperty("turnOrder").EnumerateArray().Select(id => id.GetGuid()));
            Assert.Equal(
                ["displayName", "isBot", "isConnected", "isReady", "playerId", "turnOrder"],
                started.GetProperty("players")[0].EnumerateObject().Select(property => property.Name).Order());
            var cards = started.GetProperty("startingCards").EnumerateArray().ToList();
            Assert.Equal([host.PlayerId, guest.PlayerId], cards.Select(card => card.GetProperty("playerId").GetGuid()));
            Assert.All(cards, card => Assert.Equal(
                ["artist", "releaseYear", "title"],
                card.GetProperty("card").EnumerateObject().Select(property => property.Name).Order()));
        }

        await using var context = _database.CreateDbContext();
        var stored = await context.GameSessions.SingleAsync(session => session.Id == sessionId);
        Assert.Equal(GameStatus.InProgress, stored.Status);
        Assert.Equal(host.PlayerId, stored.HostPlayerId);
        Assert.Equal(
            new[] { host.PlayerId, guest.PlayerId }.Order(),
            (await context.GamePlayers.Where(seat => seat.SessionId == sessionId).Select(seat => seat.Id).ToListAsync()).Order());
    }

    [Fact]
    public async Task Scanner_StartsTurnsForBothClientsAndCyclesAfterTimeout()
    {
        var (_, _, host, guest) = await LobbyAsync();
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await host.Hub.WaitForAsync("GameStarted");
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();

        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        Guid? firstRound = null;
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var turn = await hub.WaitForAsync("TurnStarted");
            firstRound ??= turn.GetProperty("roundId").GetGuid();
            Assert.Equal(firstRound, turn.GetProperty("roundId").GetGuid());
            Assert.Equal(host.PlayerId, turn.GetProperty("activePlayerId").GetGuid());
            Assert.Equal(1, turn.GetProperty("roundNumber").GetInt32());
            Assert.Equal(_time.GetUtcNow().AddSeconds(45), turn.GetProperty("deadlineUtc").GetDateTimeOffset());
            Assert.Equal(_time.GetUtcNow(), turn.GetProperty("serverNowUtc").GetDateTimeOffset());
            Assert.Equal(["activePlayerId", "deadlineUtc", "roundId", "roundNumber", "serverNowUtc"],
                turn.EnumerateObject().Select(property => property.Name).Order());
        }

        _time.Advance(TimeSpan.FromSeconds(45));
        await scanner.ScanOnceAsync();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var turn = await hub.WaitForAsync("TurnStarted", nth: 2);
            Assert.Equal(guest.PlayerId, turn.GetProperty("activePlayerId").GetGuid());
            Assert.Equal(2, turn.GetProperty("roundNumber").GetInt32());
            Assert.NotEqual(firstRound, turn.GetProperty("roundId").GetGuid());
            Assert.Equal(_time.GetUtcNow().AddSeconds(45), turn.GetProperty("deadlineUtc").GetDateTimeOffset());
        }
    }

    [Fact]
    public async Task Scanner_RemovesIdleLobbyAndMarksAuditEvenWhenAnotherRoomFails()
    {
        var host = NewGuest("Host");
        var (code, sessionId) = await CreateRoomAsync(host, await AddDeckAsync(20));
        var registry = _factory.Services.GetRequiredService<GameSessionRegistry>();
        // Invalid live state makes BeginTurn fail; the scanner must contain that failure to this room.
        Assert.True(registry.TryAdd(new GameSession
        {
            RoomCode = RoomCode.Generate(),
            DeckId = Guid.NewGuid(),
            TargetCards = 10,
            CreatorIdentityId = Guid.NewGuid(),
            Phase = GamePhase.BetweenTurns,
            PhaseDeadline = _time.GetUtcNow(),
        }));
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        _time.Advance(TimeSpan.FromMinutes(29));
        await scanner.ScanOnceAsync();
        Assert.True(RoomCode.TryParse(code, out var roomCode));
        Assert.True(registry.TryGet(roomCode, out _));
        _time.Advance(TimeSpan.FromMinutes(1));
        await scanner.ScanOnceAsync();

        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await host.Http.GetAsync($"/api/rooms/{code}")).StatusCode);
        await using var context = _database.CreateDbContext();
        Assert.Equal(GameStatus.Abandoned, (await context.GameSessions.SingleAsync(row => row.Id == sessionId)).Status);
    }

    [Fact]
    public async Task ASecondConnectionForTheSameSeat_EvictsTheFirst()
    {
        var (code, _, host, guest) = await LobbyAsync();
        var replacement = await ConnectAsync(guest.Guest);

        await replacement.InvokeAsync("JoinRoom", new { roomCode = code });

        await guest.Hub.WaitForErrorAsync("SeatTakenOver");
        // The evicted connection can no longer act for the seat, and the room no longer reaches it.
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await guest.Hub.WaitForErrorAsync("SeatTakenOver", nth: 2);
        await replacement.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.WaitForAsync("PlayerReadyChanged", About(guest.PlayerId));
        await replacement.WaitForAsync("PlayerReadyChanged", About(guest.PlayerId));
        Assert.False(guest.Hub.HasReceived("PlayerReadyChanged"));
    }

    [Fact]
    public async Task AnEvictedConnectionClosing_LeavesTheSeatInTheRoom()
    {
        var (code, _, host, guest) = await LobbyAsync();
        var replacement = await ConnectAsync(guest.Guest);
        await replacement.InvokeAsync("JoinRoom", new { roomCode = code });
        await guest.Hub.WaitForErrorAsync("SeatTakenOver");

        await guest.Hub.DisposeAsync();
        await replacement.InvokeAsync("SetReady", new { ready = true });

        await host.Hub.WaitForAsync("PlayerReadyChanged", About(guest.PlayerId));
        Assert.False(host.Hub.HasReceived("PlayerLeft"));
    }
}
