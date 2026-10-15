using System.Net;
using Hitster.Api.BackgroundServices;
using Hitster.Api.Tests.TestInfrastructure;
using Hitster.Application.Game;
using Hitster.Domain.Entities;
using Hitster.Domain.ValueObjects;
using Hitster.Infrastructure.ExternalServices;
using Microsoft.Extensions.DependencyInjection;

namespace Hitster.Api.Tests.Hubs;

public sealed partial class GameHubTests
{
    [Fact]
    public async Task RoundStart_BroadcastsOneOpaqueAudioTokenSharedByTheRoom()
    {
        var (_, host, guest) = await StartedGameAsync(session =>
            session.DrawPile = new DrawPile([MysteryTrack()], new Random(0)));
        var first = await host.Hub.WaitForAsync("AudioReady");
        var second = await guest.Hub.WaitForAsync("AudioReady");
        Assert.Equal(["audioToken"], first.EnumerateObject().Select(property => property.Name));
        Assert.NotEqual(Guid.Empty, first.GetProperty("audioToken").GetGuid());
        Assert.Equal(first.GetRawText(), second.GetRawText());
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            Assert.Equal(["TurnStarted", "AudioReady"], hub.Received
                .SkipWhile(e => e.Name != "TurnStarted").Select(e => e.Name));
        }
    }

    [Fact]
    public async Task AudioToken_ResolvesToRoundAndSession_AndExpiresAbsolutelyAfterNinetySeconds()
    {
        var (code, host, _) = await StartedGameAsync(session =>
            session.DrawPile = new DrawPile([MysteryTrack()], new Random(0)));
        var ready = await host.Hub.WaitForAsync("AudioReady");
        var token = ready.GetProperty("audioToken").GetGuid();
        using var scope = _factory.Services.CreateScope();
        var audio = scope.ServiceProvider.GetRequiredService<AudioTokenService>();
        var entry = Assert.IsType<AudioTokenEntry>(audio.Find(token));
        Assert.Equal(PreviewHttpHandler.PreviewUrl, entry.PreviewUrl);
        Assert.Equal((await host.Hub.WaitForAsync("TurnStarted")).GetProperty("roundId").GetGuid(), entry.RoundId);
        Assert.Equal(_time.GetUtcNow().AddSeconds(90), entry.ExpiresAt);
        Assert.True(RoomCode.TryParse(code, out var roomCode));
        var room = await _factory.Services.GetRequiredService<GameSessionRegistry>().WithSessionAsync(
            roomCode, session => Task.FromResult(session.Id));
        Assert.Equal(room.Value, entry.SessionId);
        Assert.Contains(_previewHttp.Requests, uri => uri.AbsoluteUri == "https://api.deezer.com/track/123456789");
        Assert.Null(audio.Find(Guid.NewGuid()));
        _time.Advance(TimeSpan.FromSeconds(89));
        Assert.Equal(entry, audio.Find(token));
        Assert.Equal(entry, audio.Find(token)); // Multiple clients can use the same credential.
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(audio.Find(token));
    }

    [Fact]
    public async Task Skip_AndNextTurn_IssueFreshTokensWithoutChangingTheSkipDeadline()
    {
        var (_, host, guest) = await StartedGameAsync();
        var first = (await host.Hub.WaitForAsync("AudioReady")).GetProperty("audioToken").GetGuid();
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.InvokeAsync("UseSkipToken");
        var skipped = (await host.Hub.WaitForAsync("AudioReady", nth: 2)).GetProperty("audioToken").GetGuid();
        Assert.NotEqual(first, skipped);
        Assert.Equal(skipped, (await guest.Hub.WaitForAsync("AudioReady", nth: 2)).GetProperty("audioToken").GetGuid());
        using var scope = _factory.Services.CreateScope();
        var audio = scope.ServiceProvider.GetRequiredService<AudioTokenService>();
        Assert.Equal(audio.Find(first)!.RoundId, audio.Find(skipped)!.RoundId);
        _time.Advance(TimeSpan.FromSeconds(45));
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        await scanner.ScanOnceAsync();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        var next = (await host.Hub.WaitForAsync("AudioReady", nth: 3)).GetProperty("audioToken").GetGuid();
        Assert.NotEqual(skipped, next);
        Assert.NotEqual(audio.Find(skipped)!.RoundId, audio.Find(next)!.RoundId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnavailablePreview_StillStartsAndResolvesTheTurn_WithoutLeakingAnError(bool failedRequest)
    {
        if (failedRequest)
            _previewHttp.Status = HttpStatusCode.ServiceUnavailable;
        else
            _previewHttp.Preview = null;
        var (_, host, guest) = await StartedGameAsync();
        _time.Advance(TimeSpan.FromSeconds(45));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            await hub.WaitForAsync("RoundResolved");
            Assert.False(hub.HasReceived("AudioReady"));
            Assert.False(hub.HasReceived("GameError"));
        }
    }

}
