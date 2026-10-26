using System.Net.Http.Json;
using System.Text.Json;
using Cronotune.Api.BackgroundServices;
using Cronotune.Application.Game;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

// The room's target cards (CONTEXT.md "Target cards"): the host picks one of the presets in the lobby, every client
// hears about it, and the game ends when a Timeline reaches it.
public sealed partial class GameHubTests
{
    [Fact]
    public async Task SetTargetCards_ByTheHost_TellsTheRoom()
    {
        var (_, _, host, guest) = await LobbyAsync();

        await host.Hub.InvokeAsync("SetTargetCards", new { targetCards = 15 });

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var changed = await hub.WaitForAsync("TargetCardsChanged");
            Assert.Equal(["targetCards"], changed.EnumerateObject().Select(property => property.Name));
            Assert.Equal(15, changed.GetProperty("targetCards").GetInt32());
        }
    }

    [Fact]
    public async Task SetTargetCards_ByAGuest_IsNotHost()
    {
        var (code, _, _, guest) = await LobbyAsync();

        await guest.Hub.InvokeAsync("SetTargetCards", new { targetCards = 15 });

        await guest.Hub.WaitForErrorAsync("NotHost");
        Assert.Equal(10, (await LobbyStateAsync(guest.Guest, code)).GetProperty("targetCards").GetInt32());
    }

    [Theory]
    [InlineData(7)]
    [InlineData(2)]
    [InlineData(25)]
    [InlineData(null)]
    public async Task SetTargetCards_OutsideThePresets_IsInvalidTargetCards(int? targetCards)
    {
        var (code, _, host, guest) = await LobbyAsync();

        await host.Hub.InvokeAsync("SetTargetCards", new { targetCards });

        await host.Hub.WaitForErrorAsync("InvalidTargetCards");
        Assert.False(guest.Hub.HasReceived("TargetCardsChanged"));
        Assert.Equal(10, (await LobbyStateAsync(guest.Guest, code)).GetProperty("targetCards").GetInt32());
    }

    [Fact]
    public async Task SetTargetCards_AfterStartGame_IsGameAlreadyStarted()
    {
        var (code, host, _) = await StartedGameAsync();

        await host.Hub.InvokeAsync("SetTargetCards", new { targetCards = 15 });

        await host.Hub.WaitForErrorAsync("GameAlreadyStarted");
        Assert.Equal(10, (await LobbyStateAsync(host.Guest, code)).GetProperty("targetCards").GetInt32());
    }

    [Fact]
    public async Task SetTargetCards_ToTheCurrentValue_TellsNobody()
    {
        var (_, _, host, guest) = await LobbyAsync();

        await host.Hub.InvokeAsync("SetTargetCards", new { targetCards = 10 });
        await host.Hub.InvokeAsync("SetTargetCards", new { targetCards = 20 });

        var changed = await guest.Hub.WaitForAsync("TargetCardsChanged");
        Assert.Equal(20, changed.GetProperty("targetCards").GetInt32());
        Assert.Single(guest.Hub.Received, e => e.Name == "TargetCardsChanged");
    }

    [Fact]
    public async Task TheTargetCards_ReachRestCallersAndAReconnectingClient()
    {
        var (code, _, host, guest) = await LobbyAsync();
        Assert.Equal(10, (await LobbyStateAsync(guest.Guest, code)).GetProperty("targetCards").GetInt32());
        await host.Hub.InvokeAsync("SetTargetCards", new { targetCards = 15 });
        await guest.Hub.WaitForAsync("TargetCardsChanged");

        Assert.Equal(15, (await LobbyStateAsync(guest.Guest, code)).GetProperty("targetCards").GetInt32());
        var joined = await (await guest.Guest.Http.PostAsync($"/api/rooms/{code}/join", content: null))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(15, joined.GetProperty("targetCards").GetInt32());

        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await guest.Hub.WaitForAsync("GameStarted");
        await guest.Hub.DisposeAsync();
        var returning = await ConnectAsync(guest.Guest);
        await returning.InvokeAsync("JoinRoom", new { roomCode = code });

        var state = await returning.WaitForAsync("GameState");
        Assert.Equal(15, state.GetProperty("targetCards").GetInt32());
    }

    [Fact]
    public async Task AGameWithFiveTargetCards_EndsWhenATimelineReachesFive()
    {
        var (code, _, host, guest) = await LobbyAsync();
        await host.Hub.InvokeAsync("SetTargetCards", new { targetCards = 5 });
        await guest.Hub.WaitForAsync("TargetCardsChanged");
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await host.Hub.WaitForAsync("GameStarted");
        // Four cards on the host's Timeline, so the placement below makes the fifth.
        await SetSessionAsync(code, session => AddCards(session.FindSeat(host.PlayerId)!, 4));
        _time.Advance(TimeSpan.FromSeconds(5));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        await host.Hub.WaitForAsync("TurnStarted");
        await PreparePlacementAsync(code, host);

        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var ended = await hub.WaitForAsync("GameEnded");
            Assert.Equal(host.PlayerId, ended.GetProperty("winnerId").GetGuid());
        }
    }

    [Fact]
    public async Task TheTargetCards_SurviveReturnToLobby_AndCanBeChangedAgainThere()
    {
        var (code, _, host, guest) = await EndedGameAsync(targetCards: 5);
        await host.Hub.InvokeAsync("ReturnToLobby");
        await guest.Hub.WaitForAsync("ReturnedToLobby");

        Assert.Equal(5, (await LobbyStateAsync(guest.Guest, code)).GetProperty("targetCards").GetInt32());
        await SeatAsync(host.Guest, code);
        await host.Hub.InvokeAsync("JoinRoom", new { roomCode = code });
        await host.Hub.WaitForAsync("GameState");
        await host.Hub.InvokeAsync("SetTargetCards", new { targetCards = 20 });

        await host.Hub.WaitForAsync("TargetCardsChanged", payload => payload.GetProperty("targetCards").GetInt32() == 20);
        Assert.Equal(20, (await LobbyStateAsync(guest.Guest, code)).GetProperty("targetCards").GetInt32());
    }

    [Fact]
    public async Task AfterALobbyHostHandover_TheNewHostCanChangeTheTargetCards_AndTheFormerHostCannot()
    {
        var (code, _, host, guest) = await LobbyAsync();
        var third = await JoinAsync(code, "Third");
        await host.Hub.DisposeAsync();
        await third.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(host.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());
        _time.Advance(DeadlineDecision.ReconnectGraceWindow);
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        await third.Hub.WaitForAsync("HostChanged");

        await guest.Hub.InvokeAsync("SetTargetCards", new { targetCards = 15 });

        var changed = await third.Hub.WaitForAsync("TargetCardsChanged");
        Assert.Equal(15, changed.GetProperty("targetCards").GetInt32());
        // The creator does not take the room back by joining again.
        await SeatAsync(host.Guest, code);
        var former = await ConnectAsync(host.Guest);
        await former.InvokeAsync("JoinRoom", new { roomCode = code });
        await former.WaitForAsync("GameState");
        await former.InvokeAsync("SetTargetCards", new { targetCards = 5 });
        await former.WaitForErrorAsync("NotHost");
        Assert.Equal(15, (await LobbyStateAsync(third.Guest, code)).GetProperty("targetCards").GetInt32());
    }
}
