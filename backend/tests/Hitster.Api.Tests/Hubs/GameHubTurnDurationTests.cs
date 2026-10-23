using System.Net.Http.Json;
using System.Text.Json;
using Hitster.Api.BackgroundServices;
using Hitster.Application.Game;
using Microsoft.Extensions.DependencyInjection;

namespace Hitster.Api.Tests.Hubs;

// The room's Turn duration (CONTEXT.md "Turn duration"): the host picks it in the lobby, every client hears about it.
public sealed partial class GameHubTests
{
    [Fact]
    public async Task SetTurnDuration_ByTheHost_TellsTheRoom()
    {
        var (_, _, host, guest) = await LobbyAsync();

        await host.Hub.InvokeAsync("SetTurnDuration", new { seconds = 60 });

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var changed = await hub.WaitForAsync("TurnDurationChanged");
            Assert.Equal(["seconds"], changed.EnumerateObject().Select(property => property.Name));
            Assert.Equal(60, changed.GetProperty("seconds").GetInt32());
        }
    }

    [Fact]
    public async Task SetTurnDuration_ByAGuest_IsNotHost()
    {
        var (code, _, _, guest) = await LobbyAsync();

        await guest.Hub.InvokeAsync("SetTurnDuration", new { seconds = 60 });

        await guest.Hub.WaitForErrorAsync("NotHost");
        Assert.Equal(45, (await LobbyStateAsync(guest.Guest, code)).GetProperty("turnDurationSeconds").GetInt32());
    }

    [Theory]
    [InlineData(40)]
    [InlineData(0)]
    [InlineData(500)]
    [InlineData(null)]
    public async Task SetTurnDuration_OutsideThePresets_IsInvalidTurnDuration(int? seconds)
    {
        var (code, _, host, _) = await LobbyAsync();

        await host.Hub.InvokeAsync("SetTurnDuration", new { seconds });

        await host.Hub.WaitForErrorAsync("InvalidTurnDuration");
        Assert.Equal(45, (await LobbyStateAsync(host.Guest, code)).GetProperty("turnDurationSeconds").GetInt32());
    }

    [Fact]
    public async Task SetTurnDuration_AfterStartGame_IsGameAlreadyStarted()
    {
        var (code, host, _) = await StartedGameAsync();

        await host.Hub.InvokeAsync("SetTurnDuration", new { seconds = 60 });

        await host.Hub.WaitForErrorAsync("GameAlreadyStarted");
        Assert.Equal(45, (await LobbyStateAsync(host.Guest, code)).GetProperty("turnDurationSeconds").GetInt32());
    }

    [Fact]
    public async Task SetTurnDuration_ToTheCurrentValue_TellsNoOne()
    {
        var (_, _, host, guest) = await LobbyAsync();

        await host.Hub.InvokeAsync("SetTurnDuration", new { seconds = 45 });
        await host.Hub.InvokeAsync("SetTurnDuration", new { seconds = 90 });

        var changed = await guest.Hub.WaitForAsync("TurnDurationChanged");
        Assert.Equal(90, changed.GetProperty("seconds").GetInt32());
        Assert.Single(guest.Hub.Received, e => e.Name == "TurnDurationChanged");
    }

    [Fact]
    public async Task TheTurnDuration_ReachesRestCallersAndAReconnectingClient()
    {
        var (code, _, host, guest) = await LobbyAsync();
        Assert.Equal(45, (await LobbyStateAsync(guest.Guest, code)).GetProperty("turnDurationSeconds").GetInt32());
        await host.Hub.InvokeAsync("SetTurnDuration", new { seconds = 30 });
        await guest.Hub.WaitForAsync("TurnDurationChanged");

        Assert.Equal(30, (await LobbyStateAsync(guest.Guest, code)).GetProperty("turnDurationSeconds").GetInt32());
        var joined = await (await guest.Guest.Http.PostAsync($"/api/rooms/{code}/join", content: null))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(30, joined.GetProperty("turnDurationSeconds").GetInt32());

        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await guest.Hub.WaitForAsync("GameStarted");
        await guest.Hub.DisposeAsync();
        var returning = await ConnectAsync(guest.Guest);
        await returning.InvokeAsync("JoinRoom", new { roomCode = code });

        var state = await returning.WaitForAsync("GameState");
        Assert.Equal(30, state.GetProperty("turnDurationSeconds").GetInt32());
    }

    [Theory]
    [InlineData(30)]
    [InlineData(90)]
    public async Task TheTurnDuration_SetsTheTurnsDeadline_AndExpiryStillAutoPlaces(int seconds)
    {
        var (_, _, host, guest) = await LobbyAsync();
        await host.Hub.InvokeAsync("SetTurnDuration", new { seconds });
        await guest.Hub.WaitForAsync("TurnDurationChanged");
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await host.Hub.WaitForAsync("GameStarted");
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();

        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var turn = await hub.WaitForAsync("TurnStarted");
            Assert.Equal(_time.GetUtcNow().AddSeconds(seconds), turn.GetProperty("deadlineUtc").GetDateTimeOffset());
        }

        _time.Advance(TimeSpan.FromSeconds(seconds - 1));
        await scanner.ScanOnceAsync();
        Assert.False(host.Hub.HasReceived("RoundResolved"));
        _time.Advance(TimeSpan.FromSeconds(1));
        await scanner.ScanOnceAsync();
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var resolved = await hub.WaitForAsync("RoundResolved");
            Assert.Equal((await hub.WaitForAsync("TurnStarted")).GetProperty("roundId").GetGuid(),
                resolved.GetProperty("roundId").GetGuid());
        }
    }

    [Fact]
    public async Task UseSkipToken_RestartsTheDeadlineAtTheRoomsTurnDuration()
    {
        var (code, host, guest) = await StartedGameAsync(session => session.TurnDurationSeconds = 90);
        await PreparePlacementAsync(code, host);
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
        _time.Advance(TimeSpan.FromSeconds(20));

        await host.Hub.InvokeAsync("UseSkipToken");

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var deadline = await hub.WaitForAsync("DeadlineChanged");
            Assert.Equal(_time.GetUtcNow().AddSeconds(90), deadline.GetProperty("deadlineUtc").GetDateTimeOffset());
        }
    }

    [Fact]
    public async Task TheTurnDuration_SurvivesReturnToLobby_CanBeChangedThere_AndTheNextGameUsesIt()
    {
        var (code, _, host, guest) = await EndedGameAsync(turnDurationSeconds: 60);
        await host.Hub.InvokeAsync("ReturnToLobby");
        await guest.Hub.WaitForAsync("ReturnedToLobby");
        Assert.Equal(60, (await LobbyStateAsync(guest.Guest, code)).GetProperty("turnDurationSeconds").GetInt32());

        await SeatAsync(host.Guest, code);
        await host.Hub.InvokeAsync("JoinRoom", new { roomCode = code });
        var guestSeat = await SeatAsync(guest.Guest, code);
        await guest.Hub.InvokeAsync("JoinRoom", new { roomCode = code });
        await host.Hub.WaitForAsync("PlayerJoined", About(guestSeat));
        await host.Hub.InvokeAsync("SetTurnDuration", new { seconds = 30 });
        await guest.Hub.WaitForAsync("TurnDurationChanged", nth: 2);
        Assert.Equal(30, (await LobbyStateAsync(guest.Guest, code)).GetProperty("turnDurationSeconds").GetInt32());
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.WaitForAsync("PlayerReadyChanged", About(guestSeat));
        await host.Hub.InvokeAsync("StartGame");
        await host.Hub.WaitForAsync("GameStarted", nth: 2);
        _time.Advance(TimeSpan.FromSeconds(5));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();

        var turn = await host.Hub.WaitForAsync("TurnStarted", nth: 2);
        Assert.Equal(_time.GetUtcNow().AddSeconds(30), turn.GetProperty("deadlineUtc").GetDateTimeOffset());
    }

    [Fact]
    public async Task SetTurnDuration_AfterALobbyHostHandover_IsTheNewHostsToChange()
    {
        var (code, _, host, guest) = await LobbyAsync();
        await host.Hub.DisposeAsync();
        await guest.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(host.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());
        _time.Advance(DeadlineDecision.ReconnectGraceWindow);
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        await guest.Hub.WaitForAsync("HostChanged");

        await guest.Hub.InvokeAsync("SetTurnDuration", new { seconds = 90 });

        var changed = await guest.Hub.WaitForAsync("TurnDurationChanged");
        Assert.Equal(90, changed.GetProperty("seconds").GetInt32());
        Assert.Equal(90, (await LobbyStateAsync(guest.Guest, code)).GetProperty("turnDurationSeconds").GetInt32());

        // The former host comes back through a new seat as an ordinary player, so the change is no longer theirs.
        await SeatAsync(host.Guest, code);
        var returning = await ConnectAsync(host.Guest);
        await returning.InvokeAsync("JoinRoom", new { roomCode = code });
        await returning.InvokeAsync("SetTurnDuration", new { seconds = 30 });
        await returning.WaitForErrorAsync("NotHost");
        Assert.Equal(90, (await LobbyStateAsync(guest.Guest, code)).GetProperty("turnDurationSeconds").GetInt32());
    }
}
