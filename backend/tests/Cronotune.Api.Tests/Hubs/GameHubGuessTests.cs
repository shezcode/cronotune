using Cronotune.Api.BackgroundServices;
using Cronotune.Application.Game;
using Cronotune.Domain.ValueObjects;
using Cronotune.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

public sealed partial class GameHubTests
{
    private async Task<(string Code, Player Host, Player Guest)> StartedGameAsync(Action<GameSession>? beforeTurn = null, Guest? hostIdentity = null)
    {
        var (code, _, host, guest) = await LobbyAsync(trackTitle: "Don't Stop Me Now (2011 Remaster)", hostIdentity: hostIdentity);
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await host.Hub.WaitForAsync("GameStarted");
        if (beforeTurn is not null)
        {
            await SetSessionAsync(code, beforeTurn);
        }
        _time.Advance(TimeSpan.FromSeconds(5));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        await host.Hub.WaitForAsync("TurnStarted");
        await guest.Hub.WaitForAsync("TurnStarted");
        if (_previewHttp.Preview is not null && _previewHttp.Status == System.Net.HttpStatusCode.OK)
        {
            await host.Hub.WaitForAsync("AudioReady");
            await guest.Hub.WaitForAsync("AudioReady");
        }
        return (code, host, guest);
    }

    // The deadline auto-places the active player's card, resolving the round the way a placement would.
    private async Task ResolveByDeadlineAsync()
    {
        _time.Advance(TimeSpan.FromSeconds(45));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SubmitGuess_RightOrWrong_SendsIdenticalTrafficAndSnapshotsUntilTheRoundResolves(bool correct)
    {
        var (code, host, guest) = await StartedGameAsync();
        var hostSeen = host.Hub.Received.Count;
        var guestSeen = guest.Hub.Received.Count;

        await host.Hub.InvokeAsync("SubmitGuess", new { title = correct ? "dont stop me now" : "wrong title", artist = "Artist" });
        // Each connection runs its calls in order, so these replies come after anything the guess published.
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.WaitForErrorAsync("GuessAlreadySubmitted");
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await guest.Hub.WaitForErrorAsync("GameAlreadyStarted");

        Assert.Equal(["GameError"], host.Hub.Received.Skip(hostSeen).Select(e => e.Name));
        Assert.Equal(["GameError"], guest.Hub.Received.Skip(guestSeen).Select(e => e.Name));
        // A client reconnecting mid-turn sees the tokens as they were before the guess.
        var returning = await ConnectAsync(guest.Guest);
        await returning.InvokeAsync("JoinRoom", new { roomCode = code });
        var tokens = (await returning.WaitForAsync("GameState")).GetProperty("tokens");
        Assert.Equal(0, tokens.GetProperty(host.PlayerId.ToString()).GetInt32());
        Assert.Equal(0, tokens.GetProperty(guest.PlayerId.ToString()).GetInt32());

        await ResolveByDeadlineAsync();
        Assert.Equal(correct, (await returning.WaitForAsync("RoundResolved")).GetProperty("tokenAwarded").GetBoolean());
    }

    [Theory]
    [InlineData("right")]
    [InlineData("wrong")]
    [InlineData("deadline")]
    public async Task SubmitGuess_Correct_EarnsTheTokenWhenTheRoundResolves(string resolution)
    {
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
        if (resolution == "deadline")
        {
            await ResolveByDeadlineAsync();
        }
        else
        {
            await host.Hub.InvokeAsync("SubmitPlacement", resolution == "right"
                ? new { lowerBoundYear = (int?)1980, upperBoundYear = (int?)null }
                : new { lowerBoundYear = (int?)null, upperBoundYear = (int?)1980 });
        }

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var resolved = await hub.WaitForAsync("RoundResolved");
            Assert.True(resolved.GetProperty("tokenAwarded").GetBoolean());
            var changed = await hub.WaitForAsync("TokensChanged");
            Assert.Equal(host.PlayerId, changed.GetProperty("playerId").GetGuid());
            Assert.Equal(1, changed.GetProperty("tokens").GetInt32());
            Assert.Equal(["playerId", "tokens"], changed.EnumerateObject().Select(property => property.Name).Order());
            var batch = hub.Received.SkipWhile(e => e.Name != "PlacementLocked").Take(3).Select(e => e.Name);
            Assert.Equal(["PlacementLocked", "RoundResolved", "TokensChanged"], batch);
            Assert.Single(hub.Received, e => e.Name == "TokensChanged");
        }
    }

    [Fact]
    public async Task SubmitGuess_NonActivePlayer_GetsErrorWithoutTokenBroadcast()
    {
        var (_, host, guest) = await StartedGameAsync();
        await guest.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await guest.Hub.WaitForErrorAsync("NotYourTurn");
        Assert.False(host.Hub.HasReceived("TokensChanged"));
        Assert.False(guest.Hub.HasReceived("TokensChanged"));
        Assert.False(host.Hub.HasReceived("GameError"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SubmitGuess_SecondAttemptOnSameTrack_IsRejectedEvenIfFirstWasWrong(bool firstCorrect)
    {
        var (_, host, _) = await StartedGameAsync();
        await host.Hub.InvokeAsync("SubmitGuess", new
        {
            title = firstCorrect ? "dont stop me now" : "unrelated title",
            artist = "Artist",
        });
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.WaitForErrorAsync("GuessAlreadySubmitted");
        Assert.False(host.Hub.HasReceived("TokensChanged"));
        await ResolveByDeadlineAsync();
        Assert.Equal(firstCorrect, (await host.Hub.WaitForAsync("RoundResolved")).GetProperty("tokenAwarded").GetBoolean());
        await AssertTokensAfterResolutionAsync(host.Hub, firstCorrect ? 1 : null);
    }

    // The resolution batch carries TokensChanged right after RoundResolved, or none when nothing was granted.
    private static async Task AssertTokensAfterResolutionAsync(HubClient hub, int? tokens)
    {
        if (tokens is { } expected)
        {
            Assert.Equal(expected, (await hub.WaitForAsync("TokensChanged")).GetProperty("tokens").GetInt32());
        }
        Assert.Equal(tokens is null ? 0 : 1, hub.Received.Count(e => e.Name == "TokensChanged"));
    }

    // These setup mutations prepare phases whose client operations arrive in 7.2; assertions use the hub.
    private async Task SetSessionAsync(string code, Action<GameSession> prepare)
    {
        Assert.True(RoomCode.TryParse(code, out var roomCode));
        await _factory.Services.GetRequiredService<GameSessionRegistry>().WithSessionAsync(roomCode, session =>
        {
            prepare(session);
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData(GamePhase.Lobby)]
    [InlineData(GamePhase.BetweenTurns)]
    [InlineData(GamePhase.Ended)]
    public async Task SubmitGuess_OutsidePlacementPhase_IsRejected(GamePhase phase)
    {
        var (code, host, _) = await StartedGameAsync();
        await SetSessionAsync(code, session => session.Phase = phase);
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.WaitForErrorAsync("GuessNotAllowed");
        Assert.False(host.Hub.HasReceived("TokensChanged"));
    }

    [Fact]
    public async Task SubmitGuess_AfterPlacementLocks_IsRejected()
    {
        var (code, host, _) = await StartedGameAsync();
        await SetSessionAsync(code, session => session.PlacementLocked = true);
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.WaitForErrorAsync("GuessNotAllowed");
        Assert.False(host.Hub.HasReceived("TokensChanged"));
    }

    [Fact]
    public async Task SubmitGuess_AtDeadline_IsRejectedEvenBeforeScannerRuns()
    {
        var (_, host, _) = await StartedGameAsync();
        _time.Advance(TimeSpan.FromSeconds(45));
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.WaitForErrorAsync("GuessNotAllowed");
        Assert.False(host.Hub.HasReceived("TokensChanged"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SubmitGuess_OversizedField_IsErrorAndDoesNotConsumeAttempt(bool oversizedTitle)
    {
        var (_, host, _) = await StartedGameAsync();
        await host.Hub.InvokeAsync("SubmitGuess", new
        {
            title = oversizedTitle ? new string('a', 201) : "dont stop me now",
            artist = oversizedTitle ? "Artist" : new string('a', 201),
        });
        await host.Hub.WaitForErrorAsync("InvalidGuess");
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await ResolveByDeadlineAsync();
        Assert.True((await host.Hub.WaitForAsync("RoundResolved")).GetProperty("tokenAwarded").GetBoolean());
        Assert.Equal(1, (await host.Hub.WaitForAsync("TokensChanged")).GetProperty("tokens").GetInt32());
    }

    [Theory]
    [InlineData(null, "Artist")]
    [InlineData("dont stop me now", null)]
    [InlineData(" ", "Artist")]
    [InlineData("dont stop me now", "")]
    public async Task SubmitGuess_MissingAnswer_IsInvalidGuess(string? title, string? artist)
    {
        var (_, host, _) = await StartedGameAsync();
        await host.Hub.InvokeAsync("SubmitGuess", new { title, artist });
        await host.Hub.WaitForErrorAsync("InvalidGuess");
        Assert.False(host.Hub.HasReceived("TokensChanged"));
    }

    [Fact]
    public async Task SubmitGuess_HugeMessage_ClosesOnlyTheSendingConnection()
    {
        var (_, host, guest) = await StartedGameAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => host.Hub.InvokeAsync("SubmitGuess",
            new { title = new string('a', 10000), artist = "Artist" }));
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await guest.Hub.WaitForErrorAsync("GameAlreadyStarted");
        Assert.False(guest.Hub.HasReceived("TokensChanged"));
    }

    [Fact]
    public async Task SubmitGuess_MaximumUnicodeFields_FitWithinTransportLimit()
    {
        var (_, host, _) = await StartedGameAsync();
        await host.Hub.InvokeAsync("SubmitGuess", new { title = new string('歌', 200), artist = new string('楽', 200) });
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.WaitForErrorAsync("GuessAlreadySubmitted");
        Assert.False(host.Hub.HasReceived("TokensChanged"));
    }

    [Fact]
    public async Task SubmitGuess_AtTokenCap_DoesNotAwardOrBroadcastAToken()
    {
        var (code, host, guest) = await StartedGameAsync();
        await SetSessionAsync(code, session =>
        {
            var seat = session.FindSeat(host.PlayerId)!;
            while (seat.Tokens < GamePlayer.MaxTokens)
            {
                seat.AwardToken();
            }
        });
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await ResolveByDeadlineAsync();
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            Assert.False((await hub.WaitForAsync("RoundResolved")).GetProperty("tokenAwarded").GetBoolean());
            Assert.False(hub.HasReceived("TokensChanged"));
        }
        await SetSessionAsync(code, session => Assert.Equal(GamePlayer.MaxTokens, session.FindSeat(host.PlayerId)!.Tokens));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SubmitGuess_FreshTrackWithinSameTurn_ForfeitsTheOldAward_AndAllowsANewAttempt(bool guessFreshTrack)
    {
        var (code, host, _) = await StartedGameAsync();
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        // Assigning a drawn track, as UseSkipToken does, resets its guess state.
        await SetSessionAsync(code, session => session.CurrentTrack = session.DrawPile!.Draw());
        if (guessFreshTrack)
        {
            await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        }
        await ResolveByDeadlineAsync();
        Assert.Equal(guessFreshTrack, (await host.Hub.WaitForAsync("RoundResolved")).GetProperty("tokenAwarded").GetBoolean());
        await AssertTokensAfterResolutionAsync(host.Hub, guessFreshTrack ? 1 : null);
    }

    [Theory]
    [InlineData("wrong title", "Artist")]
    [InlineData("dont stop me now", "wrong artist")]
    public async Task SubmitGuess_OnlyOneCorrectAnswer_DoesNotAward(string title, string artist)
    {
        var (_, host, _) = await StartedGameAsync();
        await host.Hub.InvokeAsync("SubmitGuess", new { title, artist });
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.WaitForErrorAsync("GuessAlreadySubmitted");
        await ResolveByDeadlineAsync();
        Assert.False((await host.Hub.WaitForAsync("RoundResolved")).GetProperty("tokenAwarded").GetBoolean());
        Assert.False(host.Hub.HasReceived("TokensChanged"));
    }

    [Fact]
    public async Task SubmitGuess_ReplacedConnection_CannotActForTheActiveSeat()
    {
        var (code, host, _) = await StartedGameAsync();
        var replacement = await ConnectAsync(host.Guest);
        await replacement.InvokeAsync("JoinRoom", new { roomCode = code });
        await host.Hub.WaitForErrorAsync("SeatTakenOver");
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "wrong title", artist = "Artist" });
        await host.Hub.WaitForErrorAsync("SeatTakenOver", nth: 2);
        await replacement.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await ResolveByDeadlineAsync();
        Assert.True((await replacement.WaitForAsync("RoundResolved")).GetProperty("tokenAwarded").GetBoolean());
        Assert.Equal(1, (await replacement.WaitForAsync("TokensChanged")).GetProperty("tokens").GetInt32());
        Assert.False(host.Hub.HasReceived("TokensChanged"));
    }

}
