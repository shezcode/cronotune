using Cronotune.Api.BackgroundServices;
using Cronotune.Application.Game;
using Cronotune.Domain.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

// A game that is over stays in memory long enough for a refreshed results page or "Back to lobby", then goes.
public sealed partial class GameHubTests
{
    [Fact]
    public async Task EndedRoom_IsReachableUntilItsIdleTimeoutThenEvicted()
    {
        var (code, _, _, _) = await EndedGameAsync();
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();

        _time.Advance(DeadlineDecision.EndedRoomTimeout - TimeSpan.FromSeconds(1));
        await scanner.ScanOnceAsync();
        Assert.True(IsLive(code));

        _time.Advance(TimeSpan.FromSeconds(1));
        await scanner.ScanOnceAsync();
        Assert.False(IsLive(code));
    }

    [Fact]
    public async Task EndedRoom_ReturnsToTheLobbyJustBeforeItsIdleTimeout()
    {
        var (code, _, host, guest) = await EndedGameAsync();
        _time.Advance(DeadlineDecision.EndedRoomTimeout - TimeSpan.FromSeconds(1));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();

        await host.Hub.InvokeAsync("ReturnToLobby");

        await guest.Hub.WaitForAsync("ReturnedToLobby");
        Assert.True(IsLive(code));
    }

    [Fact]
    public async Task EndedRoom_ReleasesItsDrawPile()
    {
        var (code, _, _, _) = await EndedGameAsync();

        Assert.True(RoomCode.TryParse(code, out var roomCode));
        Assert.True(_factory.Services.GetRequiredService<GameSessionRegistry>().TryGet(roomCode, out var session));
        Assert.Null(session!.DrawPile);
    }

    [Fact]
    public async Task AbandonedRoom_CountsItsIdleTimeoutFromWhenTheScannerEndedIt()
    {
        var (code, _, host, guest) = await LobbyAsync();
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await guest.Hub.WaitForAsync("GameStarted");
        await host.Hub.DisposeAsync();
        await guest.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(host.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());
        await SetSessionAsync(code, session => session.PhaseDeadline = _time.GetUtcNow().AddHours(1));
        _time.Advance(DeadlineDecision.ReconnectGraceWindow);
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        await scanner.ScanOnceAsync();
        await guest.Hub.WaitForAsync("GameEnded");

        // The last client call was a whole grace window ago; the clock starts again when the game ends.
        _time.Advance(DeadlineDecision.EndedRoomTimeout - TimeSpan.FromSeconds(1));
        await scanner.ScanOnceAsync();
        Assert.True(IsLive(code));

        _time.Advance(TimeSpan.FromSeconds(1));
        await scanner.ScanOnceAsync();
        Assert.False(IsLive(code));
    }

    private bool IsLive(string code)
    {
        Assert.True(RoomCode.TryParse(code, out var roomCode));
        return _factory.Services.GetRequiredService<GameSessionRegistry>().TryGet(roomCode, out _);
    }
}
