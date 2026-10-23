using System.Text.Json;
using Hitster.Api.BackgroundServices;
using Microsoft.Extensions.DependencyInjection;

namespace Hitster.Api.Tests.Hubs;

public sealed partial class GameHubTests
{
    [Fact]
    public async Task PauseAndResume_MidTurn_ReachTheRoomAndAReturningPlayerSeesThePause()
    {
        var (code, host, guest) = await StartedGameAsync();
        var firstToken = (await guest.Hub.WaitForAsync("AudioReady")).GetProperty("audioToken").GetGuid();
        _time.Advance(TimeSpan.FromSeconds(40));

        await host.Hub.InvokeAsync("PauseGame");
        var pausedAt = _time.GetUtcNow();
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var paused = await hub.WaitForAsync("GamePaused");
            Assert.Equal(["pausedAtUtc"], paused.EnumerateObject().Select(property => property.Name));
            Assert.Equal(pausedAt, paused.GetProperty("pausedAtUtc").GetDateTimeOffset());
        }
        await guest.Hub.InvokeAsync("PauseGame");
        await guest.Hub.WaitForErrorAsync("NotHost");
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = (int?)null });
        await host.Hub.WaitForErrorAsync("GamePaused");

        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        _time.Advance(TimeSpan.FromMinutes(1));
        await scanner.ScanOnceAsync();
        Assert.False(guest.Hub.HasReceived("RoundResolved"));

        var returning = await ConnectAsync(guest.Guest);
        await returning.InvokeAsync("JoinRoom", new { roomCode = code });
        var state = await returning.WaitForAsync("GameState");
        Assert.Equal(pausedAt, state.GetProperty("pausedAtUtc").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("currentRound").GetProperty("deadlineUtc").ValueKind);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("audioToken").ValueKind);

        await host.Hub.InvokeAsync("ResumeGame");
        var deadline = _time.GetUtcNow().AddSeconds(10);
        var resumed = await returning.WaitForAsync("GameResumed");
        Assert.Empty(resumed.EnumerateObject());
        var token = (await returning.WaitForAsync("AudioReady")).GetProperty("audioToken").GetGuid();
        Assert.NotEqual(firstToken, token);
        Assert.Equal(deadline, (await returning.WaitForAsync("DeadlineChanged")).GetProperty("deadlineUtc").GetDateTimeOffset());
        Assert.Equal(new[] { "GameResumed", "AudioReady", "DeadlineChanged" },
            returning.Received.SkipWhile(e => e.Name != "GameResumed").Select(e => e.Name));
    }

    [Fact]
    public async Task LeaveRoom_WhilePaused_GivesUpTheSeatAtOnce()
    {
        var (_, host, guest) = await StartedGameAsync();
        await host.Hub.InvokeAsync("PauseGame");
        await guest.Hub.WaitForAsync("GamePaused");

        await guest.Hub.InvokeAsync("LeaveRoom");

        await host.Hub.WaitForAsync("PlayerLeft", About(guest.PlayerId));
        // One seat is left, so the game is abandoned.
        Assert.Equal(JsonValueKind.Null,
            (await host.Hub.WaitForAsync("GameEnded")).GetProperty("winnerId").ValueKind);
    }
}
