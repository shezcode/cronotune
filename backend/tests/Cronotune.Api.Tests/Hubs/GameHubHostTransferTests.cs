using System.Net.Http.Json;
using System.Text.Json;
using Cronotune.Api.BackgroundServices;
using Cronotune.Application.Game;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

public sealed partial class GameHubTests
{
    [Fact]
    public async Task HostLeavesBeforePlayersAttach_FirstAttachingSeatBecomesHost()
    {
        var hostGuest = NewGuest("Host");
        var (code, _) = await CreateRoomAsync(hostGuest, await AddDeckAsync(20));
        var hostId = await SeatAsync(hostGuest, code);
        var hostHub = await ConnectAsync(hostGuest);
        await hostHub.InvokeAsync("JoinRoom", new { roomCode = code });
        await hostHub.WaitForAsync("PlayerJoined", About(hostId));
        var firstGuest = NewGuest("First");
        var firstId = await SeatAsync(firstGuest, code);
        var secondGuest = NewGuest("Second");
        await SeatAsync(secondGuest, code);

        await hostHub.InvokeAsync("LeaveRoom");
        var hostChanged = await hostHub.WaitForAsync("HostChanged");
        Assert.Equal(JsonValueKind.Null, hostChanged.GetProperty("playerId").ValueKind);

        var firstHub = await ConnectAsync(firstGuest);
        await firstHub.InvokeAsync("JoinRoom", new { roomCode = code });

        var changed = await firstHub.WaitForAsync("HostChanged");
        var state = await firstHub.WaitForAsync("GameState");
        Assert.Equal(firstId, changed.GetProperty("playerId").GetGuid());
        Assert.Equal(firstId, state.GetProperty("hostPlayerId").GetGuid());
    }

    [Fact]
    public async Task HostDisconnect_InTheLobby_KeepsTheHostWhenTheyReturnWithinTheGraceWindow()
    {
        var (code, _, host, guest) = await LobbyAsync();

        await host.Hub.DisposeAsync();
        await guest.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(host.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());
        _time.Advance(DeadlineDecision.ReconnectGraceWindow - TimeSpan.FromSeconds(1));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        var returning = await ConnectAsync(host.Guest);
        await returning.InvokeAsync("JoinRoom", new { roomCode = code });

        var state = await returning.WaitForAsync("GameState");
        Assert.Equal(host.PlayerId, state.GetProperty("hostPlayerId").GetGuid());
        await guest.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(host.PlayerId)(payload) && payload.GetProperty("isConnected").GetBoolean());
        Assert.False(guest.Hub.HasReceived("HostChanged"));
    }

    [Fact]
    public async Task HostDisconnect_InTheLobby_PassesHostToTheLowestConnectedTurnOrderWhenTheGraceWindowExpires()
    {
        var (code, _, host, guest) = await LobbyAsync();
        var third = await JoinAsync(code, "Third");
        await guest.Hub.InvokeAsync("StartGame");
        await guest.Hub.WaitForErrorAsync("NotHost");

        await host.Hub.DisposeAsync();
        await third.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(host.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());
        Assert.False(third.Hub.HasReceived("HostChanged"));
        _time.Advance(DeadlineDecision.ReconnectGraceWindow);
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();

        await third.Hub.WaitForAsync("PlayerLeft", About(host.PlayerId));
        var changed = await third.Hub.WaitForAsync("HostChanged");
        Assert.Equal(guest.PlayerId, changed.GetProperty("playerId").GetGuid());
        Assert.Equal(["playerId"], changed.EnumerateObject().Select(property => property.Name));
        await guest.Hub.WaitForAsync("HostChanged");
        var lobby = await third.Guest.Http.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
        Assert.Equal(guest.PlayerId, lobby.GetProperty("hostPlayerId").GetGuid());

        // The new host can start where the same call failed for them a moment ago.
        await third.Hub.InvokeAsync("SetReady", new { ready = true });
        await guest.Hub.WaitForAsync("PlayerReadyChanged", About(third.PlayerId));
        await guest.Hub.InvokeAsync("StartGame");
        var started = await third.Hub.WaitForAsync("GameStarted");
        Assert.Equal(guest.PlayerId, started.GetProperty("hostPlayerId").GetGuid());
    }

    [Fact]
    public async Task HostDisconnect_DuringAGame_PassesHostAndKeepsItWhenTheOldHostReturns()
    {
        var (code, host, guest) = await StartedGameAsync();

        await host.Hub.DisposeAsync();

        var changed = await guest.Hub.WaitForAsync("HostChanged");
        Assert.Equal(guest.PlayerId, changed.GetProperty("playerId").GetGuid());
        var returning = await ConnectAsync(host.Guest);
        await returning.InvokeAsync("JoinRoom", new { roomCode = code });
        var state = await returning.WaitForAsync("GameState");
        Assert.Equal(guest.PlayerId, state.GetProperty("hostPlayerId").GetGuid());
        Assert.False(guest.Hub.HasReceived("HostChanged", payload => payload.GetProperty("playerId").GetGuid() == host.PlayerId));
        Assert.Single(guest.Hub.Received, received => received.Name == "HostChanged");
    }

    [Fact]
    public async Task NonHostDisconnect_DoesNotChangeTheHost()
    {
        var (_, host, guest) = await StartedGameAsync();

        await guest.Hub.DisposeAsync();
        await host.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(guest.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());

        Assert.False(host.Hub.HasReceived("HostChanged"));
    }
}
