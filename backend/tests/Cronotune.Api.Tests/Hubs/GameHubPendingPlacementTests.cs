using System.Text.Json;
using Cronotune.Api.BackgroundServices;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

// A gap the active player picked but did not confirm is where the deadline places the card; with no pick the
// deadline still places it after the latest card.
public sealed partial class GameHubTests
{
    private async Task TimeOutAsync()
    {
        _time.Advance(TimeSpan.FromSeconds(45));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
    }

    private static int? Bound(JsonElement locked, string name) =>
        locked.GetProperty(name).ValueKind == JsonValueKind.Null ? null : locked.GetProperty(name).GetInt32();

    [Theory]
    [InlineData(1970, "Correct")]
    [InlineData(1990, "Incorrect")]
    public async Task Timeout_WithAnUnconfirmedPick_PlacesTheCardThere(int year, string outcome)
    {
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host, year); // timeline [1980]
        await host.Hub.InvokeAsync("SelectPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = 1980 });

        await TimeOutAsync();

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var resolved = await hub.WaitForAsync("RoundResolved");
            var locked = await hub.WaitForAsync("PlacementLocked");
            Assert.Equal((null, 1980), (Bound(locked, "lowerBoundYear"), Bound(locked, "upperBoundYear")));
            Assert.Equal(outcome, resolved.GetProperty("outcome").GetString());
            Assert.Single(hub.Received, e => e.Name == "RoundResolved");
        }
    }

    [Fact]
    public async Task SelectPlacement_IsPrivate_AndTheLatestPickWins()
    {
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host, 1970);
        var hostBefore = host.Hub.Received.Count;
        var guestBefore = guest.Hub.Received.Count;
        await host.Hub.InvokeAsync("SelectPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });
        await host.Hub.InvokeAsync("SelectPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = 1980 });
        Assert.Equal(hostBefore, host.Hub.Received.Count);
        Assert.Equal(guestBefore, guest.Hub.Received.Count);

        await TimeOutAsync();

        var locked = await guest.Hub.WaitForAsync("PlacementLocked");
        Assert.Equal((null, 1980), (Bound(locked, "lowerBoundYear"), Bound(locked, "upperBoundYear")));
        Assert.Equal("Correct", (await guest.Hub.WaitForAsync("RoundResolved")).GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task SelectPlacement_SurvivesASkip_AndIsJudgedAgainstTheReplacement()
    {
        var (code, host, _) = await StartedGameAsync();
        await PreparePlacementAsync(code, host); // 1990, which "before 1980" gets wrong
        await SetSessionAsync(code, session =>
        {
            session.FindSeat(host.PlayerId)!.AwardToken();
            session.DrawPile = new DrawPile(
                [new Track
                {
                    DeezerId = 987654321, SpotifyId = "replacement", Title = "Replacement", Artist = "New Artist",
                    ReleaseYear = 1970, YearSource = YearSource.Deezer,
                }], new Random(0));
        });
        await host.Hub.InvokeAsync("SelectPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = 1980 });
        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForAsync("AudioReady", nth: 2);

        await TimeOutAsync();

        var resolved = await host.Hub.WaitForAsync("RoundResolved");
        Assert.Equal("Replacement", resolved.GetProperty("track").GetProperty("title").GetString());
        Assert.Equal("Correct", resolved.GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task SelectPlacement_Rejected_LeavesTheTimeoutPlacingAfterTheLatestCard()
    {
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        await guest.Hub.InvokeAsync("SelectPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = 1980 });
        await guest.Hub.WaitForErrorAsync("NotYourTurn");
        await host.Hub.InvokeAsync("SelectPlacement", new { lowerBoundYear = 1970, upperBoundYear = 2000 });
        await host.Hub.WaitForErrorAsync("InvalidPlacement");
        await host.Hub.InvokeAsync("SelectPlacement", new { lowerBoundYear = 1992, upperBoundYear = 1985 });
        await host.Hub.WaitForErrorAsync("InvalidPlacement", nth: 2);

        await TimeOutAsync();

        var locked = await host.Hub.WaitForAsync("PlacementLocked");
        Assert.Equal((1980, null), (Bound(locked, "lowerBoundYear"), Bound(locked, "upperBoundYear")));
    }

    [Fact]
    public async Task SelectPlacement_AtDeadline_IsRejected()
    {
        var (code, host, _) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        _time.Advance(TimeSpan.FromSeconds(45));
        await host.Hub.InvokeAsync("SelectPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = 1980 });
        await host.Hub.WaitForErrorAsync("PlacementNotAllowed");

        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();

        var locked = await host.Hub.WaitForAsync("PlacementLocked");
        Assert.Equal((1980, null), (Bound(locked, "lowerBoundYear"), Bound(locked, "upperBoundYear")));
    }

    [Fact]
    public async Task ConfirmedPlacement_BeatsThePick_AndThePickDoesNotCarryIntoTheNextTurn()
    {
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host);
        await host.Hub.InvokeAsync("SelectPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = 1980 });
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });
        var locked = await host.Hub.WaitForAsync("PlacementLocked");
        Assert.Equal((1980, null), (Bound(locked, "lowerBoundYear"), Bound(locked, "upperBoundYear")));

        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        await guest.Hub.WaitForAsync("TurnStarted", nth: 2);
        var guestLatest = await LatestCardYearAsync(code, guest.PlayerId);
        await TimeOutAsync();

        var next = await guest.Hub.WaitForAsync("PlacementLocked", nth: 2);
        Assert.Equal((guestLatest, null), (Bound(next, "lowerBoundYear"), Bound(next, "upperBoundYear")));
    }

    private async Task<int> LatestCardYearAsync(string code, Guid playerId)
    {
        var year = 0;
        await SetSessionAsync(code, session => year = session.FindSeat(playerId)!.Timeline.Cards[^1].ReleaseYear);
        return year;
    }
}
