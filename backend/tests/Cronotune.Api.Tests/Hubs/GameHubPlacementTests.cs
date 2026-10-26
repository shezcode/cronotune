using System.Text.Json;
using Cronotune.Api.BackgroundServices;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

public sealed partial class GameHubTests
{
    private async Task PreparePlacementAsync(string code, Player host, int year = 1990)
    {
        await SetSessionAsync(code, session =>
        {
            // Known, distinct faces keep the placement and secrecy assertions independent of the shuffle.
            var player = session.FindSeat(host.PlayerId)!;
            foreach (var card in player.Timeline.Cards)
            {
                card.ReleaseYear = 1980;
            }
            session.CurrentTrack = MysteryTrack(year);
        });
    }

    [Fact]
    public async Task SubmitPlacement_Correct_BroadcastsLockRevealAndTimelineInOrder_ThenWaitsFiveSeconds()
    {
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var changed = await hub.WaitForAsync("TimelineChanged");
            var events = hub.Received.SkipWhile(e => e.Name != "PlacementLocked").ToList();
            Assert.Equal(["PlacementLocked", "RoundResolved", "TimelineChanged"], events.Select(e => e.Name));
            var locked = events[0].Payload;
            Assert.Equal(host.PlayerId, locked.GetProperty("playerId").GetGuid());
            Assert.Equal(1980, locked.GetProperty("lowerBoundYear").GetInt32());
            Assert.Equal(JsonValueKind.Null, locked.GetProperty("upperBoundYear").ValueKind);
            var resolved = events[1].Payload;
            Assert.Equal((await hub.WaitForAsync("TurnStarted")).GetProperty("roundId").GetGuid(),
                resolved.GetProperty("roundId").GetGuid());
            Assert.Equal("Correct", resolved.GetProperty("outcome").GetString());
            Assert.Equal(host.PlayerId, resolved.GetProperty("awardedToPlayerId").GetGuid());
            Assert.False(resolved.GetProperty("tokenAwarded").GetBoolean());
            Assert.Equal("Secret Track Title", resolved.GetProperty("track").GetProperty("title").GetString());
            Assert.Equal("Secret Artist Name", resolved.GetProperty("track").GetProperty("artist").GetString());
            Assert.Equal(1990, resolved.GetProperty("track").GetProperty("releaseYear").GetInt32());
            Assert.Equal(host.PlayerId, changed.GetProperty("playerId").GetGuid());
            Assert.Equal(new[] { 1980, 1990 }, changed.GetProperty("cards").EnumerateArray()
                .Select(card => card.GetProperty("releaseYear").GetInt32()));
        }

        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        _time.Advance(TimeSpan.FromSeconds(4));
        await scanner.ScanOnceAsync();
        Assert.False(host.Hub.HasReceived("TurnStarted", e => e.GetProperty("roundNumber").GetInt32() == 2));
        _time.Advance(TimeSpan.FromSeconds(1));
        await scanner.ScanOnceAsync();
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            Assert.Equal(guest.PlayerId, (await hub.WaitForAsync("TurnStarted", nth: 2))
                .GetProperty("activePlayerId").GetGuid());
        }
    }

    [Fact]
    public async Task SubmitPlacement_NonActivePlayer_IsCallerErrorAndLeavesRoundPlayable()
    {
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        await guest.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = (int?)null });
        await guest.Hub.WaitForErrorAsync("NotYourTurn");
        Assert.False(host.Hub.HasReceived("GameError"));
        Assert.False(guest.Hub.HasReceived("PlacementLocked"));
        Assert.False(guest.Hub.HasReceived("RoundResolved"));
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });
        Assert.Equal("Correct", (await host.Hub.WaitForAsync("RoundResolved")).GetProperty("outcome").GetString());
    }

    [Theory]
    [InlineData(1992, 1985)] // Malformed: YearInterval cannot be constructed.
    [InlineData(null, null)] // Illegal: cannot claim the whole timeline when a card exists.
    [InlineData(1970, 2000)] // Illegal: these are not adjacent card years.
    public async Task SubmitPlacement_InvalidInterval_IsErrorAndLeavesRoundUntouched(int? lower, int? upper)
    {
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = lower, upperBoundYear = upper });
        await host.Hub.WaitForErrorAsync("InvalidPlacement");
        Assert.False(guest.Hub.HasReceived("PlacementLocked"));
        Assert.False(host.Hub.HasReceived("RoundResolved"));
        Assert.False(guest.Hub.HasReceived("GameError"));
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });
        Assert.True((await host.Hub.WaitForAsync("RoundResolved")).GetProperty("tokenAwarded").GetBoolean());
    }

    [Theory]
    [InlineData(GamePhase.Lobby)]
    [InlineData(GamePhase.BetweenTurns)]
    [InlineData(GamePhase.Ended)]
    public async Task SubmitPlacement_OutsidePlacementPhase_IsRejected(GamePhase phase)
    {
        var (code, host, _) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        await SetSessionAsync(code, session => session.Phase = phase);
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });
        await host.Hub.WaitForErrorAsync("PlacementNotAllowed");
        Assert.False(host.Hub.HasReceived("PlacementLocked"));
        Assert.False(host.Hub.HasReceived("RoundResolved"));
    }

    [Fact]
    public async Task SubmitPlacement_AtDeadline_IsRejected_AndScannerStillResolvesTheRound()
    {
        var (code, host, _) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        _time.Advance(TimeSpan.FromSeconds(45));
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = 1980 });
        await host.Hub.WaitForErrorAsync("PlacementNotAllowed");
        Assert.False(host.Hub.HasReceived("RoundResolved"));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        Assert.Equal("Correct", (await host.Hub.WaitForAsync("RoundResolved")).GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task SubmitPlacement_SecondSubmissionOrGuess_CannotChangeResolvedRound()
    {
        var (code, host, _) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        var claim = new { lowerBoundYear = 1980, upperBoundYear = (int?)null };
        await host.Hub.InvokeAsync("SubmitPlacement", claim);
        await host.Hub.WaitForAsync("TimelineChanged");
        await host.Hub.InvokeAsync("SubmitPlacement", claim);
        await host.Hub.WaitForErrorAsync("PlacementNotAllowed");
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
        await host.Hub.WaitForErrorAsync("GuessNotAllowed");
        Assert.Single(host.Hub.Received, e => e.Name == "RoundResolved");
        Assert.Single(host.Hub.Received, e => e.Name == "TimelineChanged");
        Assert.False(host.Hub.HasReceived("TokensChanged"));
    }

    private async Task<(string Code, Player Host, Player Guest)> EmptyTimelineGameAsync()
    {
        var (code, _, host, guest) = await LobbyAsync();
        // The normal game deals a starting card. Prepare an empty timeline explicitly to exercise the scanner's
        // boundary case without adding a production operation for removing owned cards.
        await SetSessionAsync(code, session =>
        {
            session.DrawPile = new DrawPile([MysteryTrack(), MysteryTrack()], new Random(0));
            session.Phase = GamePhase.BetweenTurns;
            session.PhaseDeadline = _time.GetUtcNow();
        });
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        await host.Hub.WaitForAsync("TurnStarted");
        return (code, host, guest);
    }

    private static Track MysteryTrack(int year = 1990) => new()
    {
        SpotifyId = "secret-spotify-id",
        DeezerId = 123456789,
        Title = "Secret Track Title",
        Artist = "Secret Artist Name",
        ReleaseYear = year,
        YearSource = YearSource.Deezer,
    };

    [Theory]
    [InlineData(false, 1990, "Correct")]
    [InlineData(false, 1970, "Incorrect")]
    [InlineData(true, 1990, "Correct")]
    public async Task Timeout_AutoPlacesAfterLatestCard_AndResolvesExactlyOnce(bool emptyTimeline, int year, string outcome)
    {
        var (code, host, guest) = emptyTimeline ? await EmptyTimelineGameAsync() : await StartedGameAsync();
        await PreparePlacementAsync(code, host, year);
        _time.Advance(TimeSpan.FromSeconds(45));
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        await scanner.ScanOnceAsync();
        await scanner.ScanOnceAsync();
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var resolved = await hub.WaitForAsync("RoundResolved");
            if (outcome == "Correct")
            {
                await hub.WaitForAsync("TimelineChanged");
            }
            else
            {
                Assert.False(hub.HasReceived("TimelineChanged"));
            }
            var locked = await hub.WaitForAsync("PlacementLocked");
            if (emptyTimeline)
            {
                Assert.Equal(JsonValueKind.Null, locked.GetProperty("lowerBoundYear").ValueKind);
            }
            else
            {
                Assert.Equal(1980, locked.GetProperty("lowerBoundYear").GetInt32());
            }
            Assert.Equal(JsonValueKind.Null, locked.GetProperty("upperBoundYear").ValueKind);
            Assert.Equal(outcome, resolved.GetProperty("outcome").GetString());
            Assert.Single(hub.Received, e => e.Name == "RoundResolved");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TrackIdentity_NeverAppearsInAnyEventBeforeRoundResolved(bool timeout)
    {
        // Install the known mystery track BEFORE TurnStarted, so that event itself is in the adversarial scan.
        var (_, host, guest) = await StartedGameAsync(session =>
            session.DrawPile = new DrawPile([MysteryTrack()], new Random(0)));
        var started = await host.Hub.WaitForAsync("GameStarted");
        var startingYear = started.GetProperty("startingCards").EnumerateArray()
            .Single(card => card.GetProperty("playerId").GetGuid() == host.PlayerId)
            .GetProperty("card").GetProperty("releaseYear").GetInt32();
        await guest.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
        await guest.Hub.WaitForErrorAsync("NotYourTurn");
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
        if (timeout)
        {
            _time.Advance(TimeSpan.FromSeconds(45));
            await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        }
        else
        {
            await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = startingYear, upperBoundYear = (int?)null });
        }

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var resolved = await hub.WaitForAsync("RoundResolved");
            var turn = await hub.WaitForAsync("TurnStarted");
            // These exact values are public independently of the track. Removing them avoids false positives
            // when a random UUID or deadline happens to contain the secret year's digits.
            string[] publicValues =
            [
                host.PlayerId.ToString(), guest.PlayerId.ToString(),
                turn.GetProperty("roundId").GetString()!, turn.GetProperty("deadlineUtc").GetString()!,
                (await hub.WaitForAsync("AudioReady")).GetProperty("audioToken").GetString()!,
            ];
            var beforeReveal = hub.Received.SkipWhile(e => e.Name != "TurnStarted")
                .TakeWhile(e => e.Name != "RoundResolved").ToList();
            Assert.Equal("TurnStarted", beforeReveal[0].Name);
            Assert.Equal("PlacementLocked", beforeReveal[^1].Name);
            // A correct guess earns its token only with the reveal, so its award can't give the answer away.
            Assert.DoesNotContain(beforeReveal, e => e.Name == "TokensChanged");
            Assert.True(resolved.GetProperty("tokenAwarded").GetBoolean());
            Assert.Contains(beforeReveal, e => e.Name == "AudioReady");
            foreach (var (name, payload) in beforeReveal)
            {
                AssertNoTrackIdentity(name, publicValues);
                AssertNoTrackIdentity(payload.GetRawText(), publicValues);
                ScanPayload(payload, publicValues);
            }
            // A passing secrecy test must also prove that the real answer is eventually revealed.
            Assert.Equal("Secret Track Title", resolved.GetProperty("track").GetProperty("title").GetString());
            Assert.Equal("Secret Artist Name", resolved.GetProperty("track").GetProperty("artist").GetString());
            Assert.Equal(1990, resolved.GetProperty("track").GetProperty("releaseYear").GetInt32());
        }
    }

    private static void ScanPayload(JsonElement payload, IReadOnlyList<string> publicValues)
    {
        switch (payload.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in payload.EnumerateObject())
                {
                    AssertNoTrackIdentity(property.Name, publicValues);
                    ScanPayload(property.Value, publicValues);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in payload.EnumerateArray())
                {
                    ScanPayload(item, publicValues);
                }
                break;
            case JsonValueKind.String:
                // Decode JSON escaping before checking, including any strings in nested objects or arrays.
                AssertNoTrackIdentity(payload.GetString()!, publicValues);
                break;
            default:
                AssertNoTrackIdentity(payload.GetRawText(), publicValues);
                break;
        }
    }

    private static void AssertNoTrackIdentity(string value, IReadOnlyList<string> publicValues)
    {
        foreach (var publicValue in publicValues)
        {
            value = value.Replace(publicValue, string.Empty, StringComparison.OrdinalIgnoreCase);
        }
        foreach (var secret in new[] { "Secret Track Title", "Secret Artist Name", "1990", "secret-spotify-id", "123456789", "dzcdn.net" })
        {
            Assert.DoesNotContain(secret, value, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SubmitPlacement_WrongAfterCorrectGuess_StillEarnsTokenAndReportsActualAward(bool atCap)
    {
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        if (atCap)
        {
            await SetSessionAsync(code, session =>
            {
                var seat = session.FindSeat(host.PlayerId)!;
                while (seat.AwardToken()) { }
            });
        }
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = 1980 });
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var resolved = await hub.WaitForAsync("RoundResolved");
            Assert.Equal("Incorrect", resolved.GetProperty("outcome").GetString());
            Assert.Equal(!atCap, resolved.GetProperty("tokenAwarded").GetBoolean());
            Assert.Equal(JsonValueKind.Null, resolved.GetProperty("awardedToPlayerId").ValueKind);
            Assert.False(hub.HasReceived("TimelineChanged"));
            if (atCap)
            {
                Assert.False(hub.HasReceived("TokensChanged"));
            }
            else
            {
                Assert.Equal(1, (await hub.WaitForAsync("TokensChanged")).GetProperty("tokens").GetInt32());
            }
        }
        // Reach the host's next turn through the same deadlines the server uses. Another correct guess
        // observes that the earned token survived the wrong placement, without inspecting live state.
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        _time.Advance(TimeSpan.FromSeconds(45));
        await scanner.ScanOnceAsync();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        await host.Hub.WaitForAsync("TurnStarted", nth: 3);
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = 1980 });
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var resolved = await hub.WaitForAsync("RoundResolved", nth: 3);
            Assert.Equal(!atCap, resolved.GetProperty("tokenAwarded").GetBoolean());
            if (atCap)
            {
                Assert.False(hub.HasReceived("TokensChanged"));
            }
            else
            {
                Assert.Equal(2, (await hub.WaitForAsync("TokensChanged", nth: 2)).GetProperty("tokens").GetInt32());
            }
        }
    }
}
