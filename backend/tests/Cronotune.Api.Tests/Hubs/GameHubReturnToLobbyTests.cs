using System.Net.Http.Json;
using System.Text.Json;
using Cronotune.Api.BackgroundServices;
using Cronotune.Application.Game;
using Cronotune.Infrastructure.Persistence.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

public sealed partial class GameHubTests
{
    [Fact]
    public async Task ReturnToLobby_ByTheHost_ReopensTheRoomForEveryoneAsANewSession()
    {
        var (code, sessionId, host, guest) = await EndedGameAsync();

        await host.Hub.InvokeAsync("ReturnToLobby");

        foreach (var player in new[] { host, guest })
        {
            var returned = await player.Hub.WaitForAsync("ReturnedToLobby");
            Assert.Empty(returned.EnumerateObject());
        }
        var lobby = await guest.Guest.Http.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
        Assert.Equal("Lobby", lobby.GetProperty("status").GetString());
        var nextSessionId = lobby.GetProperty("sessionId").GetGuid();
        Assert.NotEqual(sessionId, nextSessionId);
        // Fresh seats for the same people, in the same order, waiting for their owners to attach again.
        var players = lobby.GetProperty("players").EnumerateArray().ToList();
        Assert.Equal(["Host", "Guest"], players.Select(p => p.GetProperty("displayName").GetString()));
        Assert.DoesNotContain(players, p => p.GetProperty("playerId").GetGuid() == host.PlayerId
            || p.GetProperty("playerId").GetGuid() == guest.PlayerId);
        Assert.All(players, p => Assert.False(p.GetProperty("isConnected").GetBoolean()));
        Assert.Equal([true, false], players.Select(p => p.GetProperty("isReady").GetBoolean()));
        Assert.Equal(players[0].GetProperty("playerId").GetGuid(), lobby.GetProperty("hostPlayerId").GetGuid());

        await using var context = _database.CreateDbContext();
        Assert.Equal(GameStatus.Finished, (await context.GameSessions.SingleAsync(s => s.Id == sessionId)).Status);
        Assert.Equal(GameStatus.Lobby, (await context.GameSessions.SingleAsync(s => s.Id == nextSessionId)).Status);
    }

    [Fact]
    public async Task ReturnToLobby_ThenRejoining_LetsTheSameGroupPlayAnotherGame()
    {
        var (code, _, host, guest) = await EndedGameAsync();
        await host.Hub.InvokeAsync("ReturnToLobby");
        await guest.Hub.WaitForAsync("ReturnedToLobby");

        // The client's lobby page does what a refreshed tab does: REST join for its seat, then JoinRoom.
        var hostSeat = await SeatAsync(host.Guest, code);
        await host.Hub.InvokeAsync("JoinRoom", new { roomCode = code });
        var guestSeat = await SeatAsync(guest.Guest, code);
        await guest.Hub.InvokeAsync("JoinRoom", new { roomCode = code });
        await host.Hub.WaitForAsync("PlayerJoined", About(guestSeat));
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.WaitForAsync("PlayerReadyChanged", About(guestSeat));
        await host.Hub.InvokeAsync("StartGame");

        var started = await guest.Hub.WaitForAsync("GameStarted", nth: 2);
        Assert.Equal(hostSeat, started.GetProperty("hostPlayerId").GetGuid());
        Assert.Equal([hostSeat, guestSeat], started.GetProperty("turnOrder").EnumerateArray().Select(id => id.GetGuid()));
        Assert.Equal([hostSeat, guestSeat], started.GetProperty("startingCards").EnumerateArray()
            .Select(dealt => dealt.GetProperty("playerId").GetGuid()));
    }

    [Fact]
    public async Task ReturnToLobby_ByANonHost_IsNotHost()
    {
        var (_, _, host, guest) = await EndedGameAsync();

        await guest.Hub.InvokeAsync("ReturnToLobby");

        await guest.Hub.WaitForErrorAsync("NotHost");
        Assert.False(host.Hub.HasReceived("ReturnedToLobby"));
    }

    [Theory]
    [InlineData(GamePhase.Lobby)]
    [InlineData(GamePhase.BetweenTurns)]
    [InlineData(GamePhase.AwaitingPlacement)]
    public async Task ReturnToLobby_BeforeTheGameIsOver_IsGameNotOver(GamePhase phase)
    {
        var (code, _, host, guest) = await LobbyAsync();
        await SetSessionAsync(code, session => session.Phase = phase);

        await host.Hub.InvokeAsync("ReturnToLobby");

        await host.Hub.WaitForErrorAsync("GameNotOver");
        Assert.False(guest.Hub.HasReceived("ReturnedToLobby"));
    }

    [Fact]
    public async Task ReturnToLobby_LeavesBehindPlayersWhoAlreadyLeftTheResults()
    {
        var (code, _, host, guest) = await EndedGameAsync();
        await guest.Hub.DisposeAsync();
        await host.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(guest.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());

        await host.Hub.InvokeAsync("ReturnToLobby");

        await host.Hub.WaitForAsync("ReturnedToLobby");
        var lobby = await host.Guest.Http.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
        Assert.Equal(["Host"], lobby.GetProperty("players").EnumerateArray()
            .Select(p => p.GetProperty("displayName").GetString()));
    }

    [Fact]
    public async Task HostDisconnect_AfterTheGameEnds_PassesHostSoTheRoomCanStillReturnToTheLobby()
    {
        var (_, _, host, guest) = await EndedGameAsync();

        await host.Hub.DisposeAsync();

        var changed = await guest.Hub.WaitForAsync("HostChanged");
        Assert.Equal(guest.PlayerId, changed.GetProperty("playerId").GetGuid());
        await guest.Hub.InvokeAsync("ReturnToLobby");
        await guest.Hub.WaitForAsync("ReturnedToLobby");
    }

    [Fact]
    public async Task UnattachedSeats_AfterReturningToTheLobby_ExpireLikeAnyOther()
    {
        var (code, _, host, guest) = await EndedGameAsync();
        await host.Hub.InvokeAsync("ReturnToLobby");
        await host.Hub.WaitForAsync("ReturnedToLobby");
        var hostSeat = await SeatAsync(host.Guest, code);
        await host.Hub.InvokeAsync("JoinRoom", new { roomCode = code });
        await host.Hub.WaitForAsync("PlayerJoined", About(hostSeat));

        _time.Advance(DeadlineDecision.UnattachedSeatTimeout + TimeSpan.FromSeconds(1));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();

        await host.Hub.WaitForAsync("PlayerLeft");
        var lobby = await host.Guest.Http.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
        Assert.Equal([hostSeat], lobby.GetProperty("players").EnumerateArray().Select(p => p.GetProperty("playerId").GetGuid()));
    }

    // A two-player game the host has just won; both clients have seen GameEnded.
    private async Task<(string Code, Guid SessionId, Player Host, Player Guest)> EndedGameAsync(
        int? turnDurationSeconds = null, int? targetCards = null)
    {
        var (code, sessionId, host, guest) = await LobbyAsync();
        if (turnDurationSeconds is { } seconds)
        {
            await host.Hub.InvokeAsync("SetTurnDuration", new { seconds });
            await guest.Hub.WaitForAsync("TurnDurationChanged");
        }
        if (targetCards is { } chosen)
        {
            await host.Hub.InvokeAsync("SetTargetCards", new { targetCards = chosen });
            await guest.Hub.WaitForAsync("TargetCardsChanged");
        }
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await host.Hub.WaitForAsync("GameStarted");
        await SetSessionAsync(code, session => AddCards(session.FindSeat(host.PlayerId)!, (targetCards ?? 10) - 1));
        _time.Advance(TimeSpan.FromSeconds(5));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        await host.Hub.WaitForAsync("TurnStarted");
        await PreparePlacementAsync(code, host);
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });
        await host.Hub.WaitForAsync("GameEnded");
        await guest.Hub.WaitForAsync("GameEnded");
        return (code, sessionId, host, guest);
    }
}
