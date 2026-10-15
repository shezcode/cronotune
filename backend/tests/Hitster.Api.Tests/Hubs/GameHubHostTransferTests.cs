using System.Net.Http.Json;
using System.Text.Json;

namespace Hitster.Api.Tests.Hubs;

public sealed partial class GameHubTests
{
    [Fact]
    public async Task HostDisconnect_InTheLobby_PassesHostToTheLowestConnectedTurnOrder()
    {
        var (code, _, host, guest) = await LobbyAsync();
        var third = await JoinAsync(code, "Third");
        await third.Hub.InvokeAsync("StartGame");
        await third.Hub.WaitForErrorAsync("NotHost");
        await guest.Hub.InvokeAsync("StartGame");
        await guest.Hub.WaitForErrorAsync("NotHost");

        await host.Hub.DisposeAsync();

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
        await third.Hub.InvokeAsync("StartGame");
        Assert.True(third.Hub.HasReceived("GameError", payload => payload.GetProperty("code").GetString() == "NotHost"));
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
