using Hitster.Api.BackgroundServices;
using Hitster.Application.Game;
using Hitster.Domain.ValueObjects;
using Hitster.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Hitster.Api.Tests.Hubs;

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

    [Fact]
    public async Task SubmitGuess_CorrectTitleAndArtist_BroadcastsTokenToEveryClient()
    {
        var (_, host, guest) = await StartedGameAsync();
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "ARTIST" });

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var changed = await hub.WaitForAsync("TokensChanged");
            Assert.Equal(host.PlayerId, changed.GetProperty("playerId").GetGuid());
            Assert.Equal(1, changed.GetProperty("tokens").GetInt32());
            Assert.Equal(["playerId", "tokens"], changed.EnumerateObject().Select(property => property.Name).Order());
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
        if (firstCorrect)
        {
            await host.Hub.WaitForAsync("TokensChanged");
        }
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.WaitForErrorAsync("GuessAlreadySubmitted");
        Assert.False(host.Hub.HasReceived("TokensChanged", payload => payload.GetProperty("tokens").GetInt32() > 1));
        if (!firstCorrect)
        {
            Assert.False(host.Hub.HasReceived("TokensChanged"));
        }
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
        var (code, host, _) = await StartedGameAsync();
        await SetSessionAsync(code, session =>
        {
            var seat = session.FindSeat(host.PlayerId)!;
            while (seat.Tokens < GamePlayer.MaxTokens)
            {
                seat.AwardToken();
            }
        });
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        Assert.False(host.Hub.HasReceived("TokensChanged"));
        await SetSessionAsync(code, session => Assert.False(session.TokenAwardedForCurrentTrack));
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.WaitForErrorAsync("GuessAlreadySubmitted");
    }

    [Fact]
    public async Task SubmitGuess_TokenSurvivesTurnEndingWithoutACard_AndNextTurnAllowsAnotherGuess()
    {
        var (code, host, _) = await StartedGameAsync();
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.WaitForAsync("TokensChanged");
        Assert.True(RoomCode.TryParse(code, out var roomCode));
        await using var scope = _factory.Services.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<GameCoordinator>();
        // The existing turn-ending seam represents a wrong placement until SubmitPlacement arrives in 7.2.
        await coordinator.EndTurnAsync(roomCode, cardAwarded: false);
        await coordinator.BeginTurnAsync(roomCode);
        await coordinator.EndTurnAsync(roomCode, cardAwarded: false);
        await coordinator.BeginTurnAsync(roomCode);

        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        var changed = await host.Hub.WaitForAsync("TokensChanged", nth: 2);
        Assert.Equal(host.PlayerId, changed.GetProperty("playerId").GetGuid());
        Assert.Equal(2, changed.GetProperty("tokens").GetInt32());
    }

    [Fact]
    public async Task SubmitGuess_FreshTrackWithinSameTurn_AllowsNewAttempt()
    {
        var (code, host, _) = await StartedGameAsync();
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.WaitForAsync("TokensChanged");
        // UseSkipToken draws the fresh track in 7.3. Assigning a drawn track resets its guess state.
        await SetSessionAsync(code, session => session.CurrentTrack = session.DrawPile!.Draw());
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        Assert.Equal(2, (await host.Hub.WaitForAsync("TokensChanged", nth: 2)).GetProperty("tokens").GetInt32());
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
        Assert.False(host.Hub.HasReceived("TokensChanged"));
    }

    [Fact]
    public async Task SubmitGuess_ReplacedConnection_CannotActForTheActiveSeat()
    {
        var (code, host, _) = await StartedGameAsync();
        var replacement = await ConnectAsync(host.Guest);
        await replacement.InvokeAsync("JoinRoom", new { roomCode = code });
        await host.Hub.WaitForErrorAsync("SeatTakenOver");
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.WaitForErrorAsync("SeatTakenOver", nth: 2);
        await replacement.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        Assert.Equal(1, (await replacement.WaitForAsync("TokensChanged")).GetProperty("tokens").GetInt32());
        Assert.False(host.Hub.HasReceived("TokensChanged"));
    }

}
