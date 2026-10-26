using System.Net;
using Cronotune.Api.BackgroundServices;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;
using Cronotune.Infrastructure.ExternalServices;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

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
        Assert.Equal(_previewHttp.Audio, entry.Audio);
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
    public async Task Skip_AndNextTurn_IssueFreshTokens_AndTheSkipKeepsTheRoundId()
    {
        var (code, host, guest) = await StartedGameAsync();
        var first = (await host.Hub.WaitForAsync("AudioReady")).GetProperty("audioToken").GetGuid();
        await SetSessionAsync(code, session => session.FindSeat(host.PlayerId)!.AwardToken());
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

    [Fact]
    public async Task BlockedPreview_DoesNotDelayAnotherRoomsExpiredPlacement()
    {
        var (slowCode, _, slowHost, slowGuest) = await LobbyAsync();
        var (otherCode, _, otherHost, otherGuest) = await LobbyAsync();
        foreach (var (host, guest) in new[] { (slowHost, slowGuest), (otherHost, otherGuest) })
        {
            await guest.Hub.InvokeAsync("SetReady", new { ready = true });
            await host.Hub.InvokeAsync("StartGame");
            await host.Hub.WaitForAsync("GameStarted");
        }
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        await slowHost.Hub.WaitForAsync("AudioReady");
        await otherHost.Hub.WaitForAsync("AudioReady");
        _time.Advance(TimeSpan.FromSeconds(45));
        // ConcurrentDictionary enumeration is not insertion order: make the first scanned room the slow one.
        var rooms = _factory.Services.GetRequiredService<GameSessionRegistry>();
        if (rooms.Snapshot()[0].RoomCode.Value != slowCode)
        {
            (slowCode, otherCode) = (otherCode, slowCode);
            (slowHost, otherHost) = (otherHost, slowHost);
        }
        await SetSessionAsync(slowCode, session =>
        {
            session.Phase = GamePhase.BetweenTurns;
            session.PhaseDeadline = _time.GetUtcNow();
            session.DrawPile = new DrawPile([MysteryTrack()], new Random(0));
        });
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _previewHttp.BeforeResponse = async (request, cancellationToken) =>
        {
            if (request.RequestUri!.AbsolutePath == "/track/123456789")
            {
                requested.TrySetResult();
                await release.Task.WaitAsync(cancellationToken);
            }
        };
        var scan = scanner.ScanOnceAsync();
        try
        {
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await otherHost.Hub.WaitForAsync("RoundResolved").WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(slowHost.Hub.HasReceived("TurnStarted", e => e.GetProperty("roundNumber").GetInt32() == 2));
        }
        finally
        {
            release.TrySetResult();
            await scan;
        }
        await slowHost.Hub.WaitForAsync("AudioReady", nth: 2);
    }

    // Mystery first, then a track only a prefetch asks Deezer about.
    private static DrawPile MysteryThenNext()
    {
        var pile = new DrawPile([MysteryTrack()], new Random(0));
        pile.ReturnToBottom(new Track
        {
            SpotifyId = "next-spotify-id",
            DeezerId = 987654321,
            Title = "Next Track",
            Artist = "Next Artist",
            ReleaseYear = 2000,
            YearSource = YearSource.Deezer,
        });
        return pile;
    }

    [Fact]
    public async Task HangingPrefetch_DoesNotHoldTheRoomLock()
    {
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _previewHttp.BeforeResponse = async (request, cancellationToken) =>
        {
            if (request.RequestUri!.AbsolutePath == "/track/987654321")
            {
                requested.TrySetResult();
                await release.Task.WaitAsync(cancellationToken);
            }
        };
        try
        {
            var (_, host, _) = await StartedGameAsync(session => session.DrawPile = MysteryThenNext());
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(2));

            await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" })
                .WaitAsync(TimeSpan.FromSeconds(2));
            await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });

            await host.Hub.WaitForErrorAsync("GuessAlreadySubmitted").WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task FailedPrefetch_DoesNotStopTheNextTurn()
    {
        _previewHttp.BeforeResponse = (request, _) => request.RequestUri!.AbsolutePath == "/track/987654321"
            ? throw new HttpRequestException("Deezer is down")
            : Task.CompletedTask;
        var (_, host, guest) = await StartedGameAsync(session => session.DrawPile = MysteryThenNext());
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();

        _time.Advance(TimeSpan.FromSeconds(45));
        await scanner.ScanOnceAsync();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            await hub.WaitForAsync("TurnStarted", nth: 2);
            Assert.False(hub.HasReceived("GameError"));
        }
    }
}
