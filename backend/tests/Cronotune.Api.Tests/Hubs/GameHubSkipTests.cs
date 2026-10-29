using Cronotune.Api.BackgroundServices;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

public sealed partial class GameHubTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UseSkipToken_DrawsFreshTrack_ReturnsOldTrackToBottom_AndRestartsTurnDeadline(bool guessFreshTrack)
    {
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        await SetSessionAsync(code, session => session.DrawPile = new DrawPile(
            [new Track
            {
                DeezerId = 987654321, SpotifyId = "replacement", Title = "Replacement", Artist = "New Artist",
                ReleaseYear = 2000, YearSource = YearSource.Deezer,
            }], new Random(0)));
        await SetSessionAsync(code, session => session.FindSeat(host.PlayerId)!.AwardToken());
        var turn = await host.Hub.WaitForAsync("TurnStarted");
        // A correct guess on the skipped track earns nothing: its award was still pending.
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
        _time.Advance(TimeSpan.FromSeconds(20));
        // A slow preview fetch for the replacement must not eat into the restarted clock.
        _previewHttp.BeforeResponse = (request, _) =>
        {
            if (request.RequestUri!.AbsolutePath == "/track/987654321")
                _time.Advance(TimeSpan.FromSeconds(3));
            return Task.CompletedTask;
        };
        await host.Hub.InvokeAsync("UseSkipToken");
        var restarted = _time.GetUtcNow().AddSeconds(45);
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var changed = await hub.WaitForAsync("TokensChanged");
            Assert.Equal(host.PlayerId, changed.GetProperty("playerId").GetGuid());
            Assert.Equal(0, changed.GetProperty("tokens").GetInt32());
            var drawn = await hub.WaitForAsync("AudioReady", nth: 2);
            Assert.Equal(["audioToken"], drawn.EnumerateObject().Select(property => property.Name)); // No track identity before the reveal.
            var deadline = await hub.WaitForAsync("DeadlineChanged");
            Assert.Equal(["deadlineUtc", "serverNowUtc"], deadline.EnumerateObject().Select(property => property.Name));
            Assert.Equal(restarted, deadline.GetProperty("deadlineUtc").GetDateTimeOffset());
            Assert.Equal(_time.GetUtcNow(), deadline.GetProperty("serverNowUtc").GetDateTimeOffset());
            Assert.Equal(new[] { "TokensChanged", "AudioReady", "DeadlineChanged" }, hub.Received
                .SkipWhile(e => e.Name != "TokensChanged" || e.Payload.GetProperty("tokens").GetInt32() != 0)
                .Select(e => e.Name));
            Assert.Single(hub.Received, e => e.Name == "TurnStarted");
        }
        if (guessFreshTrack)
        {
            await host.Hub.InvokeAsync("SubmitGuess", new { title = "Replacement", artist = "New Artist" });
            await host.Hub.InvokeAsync("SubmitGuess", new { title = "Replacement", artist = "New Artist" });
            await host.Hub.WaitForErrorAsync("GuessAlreadySubmitted");
            Assert.Single(host.Hub.Received, e => e.Name == "TokensChanged");
        }
        // The original deadline has passed but the restarted one has not: the turn is still open.
        _time.Advance(TimeSpan.FromSeconds(44));
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        await scanner.ScanOnceAsync();
        Assert.False(host.Hub.HasReceived("RoundResolved"));
        // The restarted deadline resolves the replacement track in the same turn: same round id and active player.
        _time.Advance(TimeSpan.FromSeconds(1));
        await scanner.ScanOnceAsync();
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var resolved = await hub.WaitForAsync("RoundResolved");
            Assert.Equal(turn.GetProperty("roundId").GetGuid(), resolved.GetProperty("roundId").GetGuid());
            Assert.Equal(host.PlayerId, resolved.GetProperty("awardedToPlayerId").GetGuid());
            Assert.Equal("Replacement", resolved.GetProperty("track").GetProperty("title").GetString());
            Assert.Equal(guessFreshTrack, resolved.GetProperty("tokenAwarded").GetBoolean());
            Assert.Equal("Correct", resolved.GetProperty("outcome").GetString());
            if (guessFreshTrack)
            {
                Assert.Equal(1, (await hub.WaitForAsync("TokensChanged", nth: 2)).GetProperty("tokens").GetInt32());
            }
            Assert.Equal(guessFreshTrack ? 2 : 1, hub.Received.Count(e => e.Name == "TokensChanged"));
        }
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        var next = await guest.Hub.WaitForAsync("TurnStarted", nth: 2);
        Assert.Equal(2, next.GetProperty("roundNumber").GetInt32());
        _time.Advance(TimeSpan.FromSeconds(45));
        await scanner.ScanOnceAsync();
        var returned = await guest.Hub.WaitForAsync("RoundResolved", nth: 2);
        Assert.Equal("Secret Track Title", returned.GetProperty("track").GetProperty("title").GetString());
    }

    [Fact]
    public async Task UseSkipToken_EmptyDrawPile_IsRejectedWithoutChangingTheTurn()
    {
        var (code, host, guest) = await StartedGameAsync();
        await SetSessionAsync(code, session =>
        {
            session.DrawPile = new DrawPile([], new Random(0));
            session.FindSeat(host.PlayerId)!.AwardToken();
            session.HasGuessedCurrentTrack = true;
            session.CorrectGuessForCurrentTrack = true;
        });
        Assert.True(RoomCode.TryParse(code, out var roomCode));
        var registry = _factory.Services.GetRequiredService<GameSessionRegistry>();
        var before = await registry.WithSessionAsync(roomCode, session => Task.FromResult((
            session.DrawPile!.Count,
            session.FindSeat(host.PlayerId)!.Tokens,
            session.CurrentTrack,
            session.CurrentAudioToken,
            session.PhaseDeadline,
            session.HasGuessedCurrentTrack,
            session.CorrectGuessForCurrentTrack,
            session.HasSkippedThisTurn)));

        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForErrorAsync("SkipNotAllowed");

        var after = await registry.WithSessionAsync(roomCode, session => Task.FromResult((
            session.DrawPile!.Count,
            session.FindSeat(host.PlayerId)!.Tokens,
            session.CurrentTrack,
            session.CurrentAudioToken,
            session.PhaseDeadline,
            session.HasGuessedCurrentTrack,
            session.CorrectGuessForCurrentTrack,
            session.HasSkippedThisTurn)));
        Assert.True(before.Found);
        Assert.True(after.Found);
        Assert.Equal(before.Value, after.Value);
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            Assert.False(hub.HasReceived("TokensChanged"));
            Assert.Single(hub.Received, e => e.Name == "AudioReady");
            Assert.False(hub.HasReceived("DeadlineChanged"));
        }
    }

    [Fact]
    public async Task SubmitPlacement_AfterSkip_IsJudgedAgainstTheReplacementTrack()
    {
        // Skipped 1990, replacement 1970, timeline [1980]: "before 1980" is right only for the replacement.
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        await SetSessionAsync(code, session => session.DrawPile = new DrawPile(
            [new Track
            {
                DeezerId = 987654321, SpotifyId = "replacement", Title = "Replacement", Artist = "New Artist",
                ReleaseYear = 1970, YearSource = YearSource.Deezer,
            }], new Random(0)));
        await SetSessionAsync(code, session => session.FindSeat(host.PlayerId)!.AwardToken());
        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForAsync("AudioReady", nth: 2);

        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = 1980 });

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var resolved = await hub.WaitForAsync("RoundResolved");
            Assert.Equal("Replacement", resolved.GetProperty("track").GetProperty("title").GetString());
            Assert.Equal("Correct", resolved.GetProperty("outcome").GetString());
        }
    }

    [Fact]
    public async Task UseSkipToken_OncePerTurn_EvenAfterFreshGuess_ResetsOnNextTurn()
    {
        var (code, host, guest) = await StartedGameAsync();
        await SetSessionAsync(code, session =>
        {
            session.FindSeat(host.PlayerId)!.AwardToken();
            session.FindSeat(host.PlayerId)!.AwardToken();
        });
        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForAsync("AudioReady", nth: 2);
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForErrorAsync("SkipNotAllowed");
        Assert.Equal(2, host.Hub.Received.Count(e => e.Name == "AudioReady"));
        Assert.Single(host.Hub.Received, e => e.Name == "TokensChanged");
        Assert.False(guest.Hub.HasReceived("GameError"));
        // The deadline restarts once, for the one skip that went through.
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            Assert.Single(hub.Received, e => e.Name == "DeadlineChanged");
        }

        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        _time.Advance(TimeSpan.FromSeconds(45));
        await scanner.ScanOnceAsync();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        _time.Advance(TimeSpan.FromSeconds(45));
        await scanner.ScanOnceAsync();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        await host.Hub.WaitForAsync("TurnStarted", nth: 3);
        await host.Hub.InvokeAsync("UseSkipToken");
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            await hub.WaitForAsync("AudioReady", nth: 5);
            // The fresh guess earned its token when the turn resolved: 1, then 2, and this skip spends one.
            Assert.Equal(2, (await hub.WaitForAsync("TokensChanged", nth: 2)).GetProperty("tokens").GetInt32());
            Assert.Equal(1, (await hub.WaitForAsync("TokensChanged", nth: 3)).GetProperty("tokens").GetInt32());
        }
    }

    [Fact]
    public async Task UseSkipToken_NoTokens_IsCallerError_AndCanRetryAfterEarningToken()
    {
        var (_, host, guest) = await StartedGameAsync();
        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForErrorAsync("SkipNotAllowed");
        Assert.False(host.Hub.HasReceived("TokensChanged"));
        Assert.Single(host.Hub.Received, e => e.Name == "AudioReady");
        Assert.False(guest.Hub.HasReceived("GameError"));
        // A correct guess earns its token only when the round resolves, so it can't fund a skip in the same turn.
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForErrorAsync("SkipNotAllowed", nth: 2);
        Assert.Single(host.Hub.Received, e => e.Name == "AudioReady");

        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        foreach (var wait in new[] { 45, 5, 45, 5 })
        {
            _time.Advance(TimeSpan.FromSeconds(wait));
            await scanner.ScanOnceAsync();
        }
        Assert.Equal(1, (await host.Hub.WaitForAsync("TokensChanged")).GetProperty("tokens").GetInt32());
        await host.Hub.WaitForAsync("TurnStarted", nth: 3);
        await host.Hub.InvokeAsync("UseSkipToken");
        Assert.Equal(0, (await host.Hub.WaitForAsync("TokensChanged", nth: 2)).GetProperty("tokens").GetInt32());
    }

    [Fact]
    public async Task UseSkipToken_NonActivePlayer_CannotSpendTokenOrChangeTrack()
    {
        var (code, host, guest) = await StartedGameAsync();
        await SetSessionAsync(code, session => session.FindSeat(guest.PlayerId)!.AwardToken());
        await guest.Hub.InvokeAsync("UseSkipToken");
        await guest.Hub.WaitForErrorAsync("NotYourTurn");
        Assert.False(host.Hub.HasReceived("GameError"));
        Assert.False(guest.Hub.HasReceived("TokensChanged"));
        Assert.Single(guest.Hub.Received, e => e.Name == "AudioReady");
        await SetSessionAsync(code, session => session.FindSeat(host.PlayerId)!.AwardToken());
        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForAsync("AudioReady", nth: 2);
    }

    [Theory]
    [InlineData(GamePhase.Lobby, false, false)]
    [InlineData(GamePhase.BetweenTurns, false, false)]
    [InlineData(GamePhase.Ended, false, false)]
    [InlineData(GamePhase.AwaitingPlacement, true, false)]
    [InlineData(GamePhase.AwaitingPlacement, false, true)]
    public async Task UseSkipToken_OutsideOpenPlacement_IsRejected(GamePhase phase, bool locked, bool expired)
    {
        var (code, host, guest) = await StartedGameAsync();
        await SetSessionAsync(code, session =>
        {
            session.FindSeat(host.PlayerId)!.AwardToken();
            session.Phase = phase;
            session.PlacementLocked = locked;
        });
        if (expired)
        {
            _time.Advance(TimeSpan.FromSeconds(45));
        }
        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForErrorAsync("SkipNotAllowed");
        Assert.False(host.Hub.HasReceived("TokensChanged"));
        Assert.Single(host.Hub.Received, e => e.Name == "AudioReady");
        Assert.False(host.Hub.HasReceived("DeadlineChanged"));
        Assert.False(guest.Hub.HasReceived("GameError"));
        // Rejection did not spend the token or consume this turn's skip.
        await SetSessionAsync(code, session =>
        {
            session.Phase = GamePhase.AwaitingPlacement;
            session.PlacementLocked = false;
            session.PhaseDeadline = _time.GetUtcNow() + TimeSpan.FromSeconds(1);
        });
        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForAsync("AudioReady", nth: 2);
        Assert.Equal(0, (await host.Hub.WaitForAsync("TokensChanged")).GetProperty("tokens").GetInt32());
    }

    [Fact]
    public async Task UseSkipToken_AfterSubmittedPlacement_IsRejected()
    {
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });
        await host.Hub.WaitForAsync("RoundResolved");
        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForErrorAsync("SkipNotAllowed");
        Assert.Single(host.Hub.Received, e => e.Name == "TokensChanged");
        Assert.Single(host.Hub.Received, e => e.Name == "AudioReady");
        Assert.False(guest.Hub.HasReceived("GameError"));
    }

    [Fact]
    public async Task UseSkipToken_ConcurrentCalls_SpendOnlyOneTokenAndDrawOnce()
    {
        var (code, host, guest) = await StartedGameAsync();
        await SetSessionAsync(code, session =>
        {
            session.FindSeat(host.PlayerId)!.AwardToken();
            session.FindSeat(host.PlayerId)!.AwardToken();
        });
        await Task.WhenAll(host.Hub.InvokeAsync("UseSkipToken"), host.Hub.InvokeAsync("UseSkipToken"));
        await host.Hub.WaitForErrorAsync("SkipNotAllowed");
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            await hub.WaitForAsync("AudioReady", nth: 2);
            Assert.Equal(2, hub.Received.Count(e => e.Name == "AudioReady"));
            Assert.Equal(1, (await hub.WaitForAsync("TokensChanged")).GetProperty("tokens").GetInt32());
            Assert.Single(hub.Received, e => e.Name == "TokensChanged");
        }
        Assert.False(guest.Hub.HasReceived("GameError"));
    }

}
