using System.Text;
using Cronotune.Application.Game;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Api.Tests.Game;

// Game and Round counters (#171), fed from what the coordinator publishes. Every test here publishes through
// GameEventMetrics, as the API does.
public sealed partial class GameCoordinatorTests
{
    private async Task<string> MetricsTextAsync()
    {
        using var stream = new MemoryStream();
        await _metrics.CollectAndExportAsTextAsync(stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private async Task PlaceAfterLatestCardAsync(GameSession session, SeatConnection active, int trackYear)
    {
        session.CurrentTrack = TrackFrom(trackYear);
        var latest = session.FindSeat(active.SeatId)!.Timeline.Cards[^1].ReleaseYear;
        await _coordinator.SubmitPlacementAsync(active, new YearInterval(latest, null));
    }

    private SeatConnection Active(GameSession session, params SeatConnection[] seats) =>
        seats.Single(seat => seat.SeatId == session.ActivePlayerId);

    [Fact]
    public async Task Metrics_CountEachGameAndRoundEventOnce()
    {
        // An abandoned game: a skip, a correct placement, a deadline auto-placement that misses, then a seat's grace
        // runs out and one connected player is not enough.
        var (abandoned, host, guest) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);
        _time.Advance(TimeSpan.FromSeconds(5));
        await _coordinator.ProcessDeadlinesAsync(abandoned.RoomCode);
        var first = Active(abandoned, host, guest);
        var second = first == host ? guest : host;
        AssertError(await _coordinator.UseSkipTokenAsync(second), GameErrorCodes.NotYourTurn);
        abandoned.FindSeat(first.SeatId)!.AwardToken();
        await _coordinator.UseSkipTokenAsync(first);
        await PlaceAfterLatestCardAsync(abandoned, first, 2000);
        _time.Advance(TimeSpan.FromSeconds(5));
        await _coordinator.ProcessDeadlinesAsync(abandoned.RoomCode);
        Assert.Equal(second.SeatId, abandoned.ActivePlayerId);
        abandoned.CurrentTrack = TrackFrom(1950); // older than every dealt card, so after the latest one misses
        _time.Advance(TimeSpan.FromSeconds(abandoned.TurnDurationSeconds));
        await _coordinator.ProcessDeadlinesAsync(abandoned.RoomCode);
        await _coordinator.DisconnectAsync(second);
        _time.Advance(TimeSpan.FromMinutes(2));
        await _coordinator.ProcessDeadlinesAsync(abandoned.RoomCode);
        Assert.Equal(GamePhase.Abandoned, abandoned.Phase);

        // A finished game: the first correct placement reaches two cards.
        var (finished, finishedHost, finishedGuest) = await ReadyLobbyAsync(targetCards: 2);
        await _coordinator.StartGameAsync(finishedHost);
        _time.Advance(TimeSpan.FromSeconds(5));
        await _coordinator.ProcessDeadlinesAsync(finished.RoomCode);
        await PlaceAfterLatestCardAsync(finished, Active(finished, finishedHost, finishedGuest), 2000);
        Assert.Equal(GamePhase.Ended, finished.Phase);

        var body = await MetricsTextAsync();

        Assert.Contains("cronotune_games_started_total 2\n", body);
        Assert.Contains("cronotune_games_ended_total{outcome=\"finished\"} 1\n", body);
        Assert.Contains("cronotune_games_ended_total{outcome=\"abandoned\"} 1\n", body);
        Assert.Contains("cronotune_rounds_resolved_total{outcome=\"correct\"} 2\n", body);
        Assert.Contains("cronotune_rounds_resolved_total{outcome=\"incorrect\"} 1\n", body);
        Assert.Contains("cronotune_skips_total 1\n", body);
        Assert.Contains("cronotune_deadline_placements_total 1\n", body);
        Assert.Contains("cronotune_game_errors_total{code=\"NotYourTurn\"} 1\n", body);
        Assert.All(body.Split('\n').Where(line => line.StartsWith("cronotune_game_errors_total{")
            && !line.Contains("NotYourTurn")), line => Assert.EndsWith(" 0", line));

        // Labels are low-cardinality enums only: never a player, room or Track.
        foreach (var value in new[] { abandoned.RoomCode.Value, finished.RoomCode.Value, host.SeatId.ToString(), "Song of" })
        {
            Assert.DoesNotContain(value, body);
        }
    }

    [Fact]
    public async Task Metrics_ReadZero_BeforeAnyGame()
    {
        var body = await MetricsTextAsync();

        Assert.Contains("cronotune_games_started_total 0\n", body);
        Assert.Contains("cronotune_games_ended_total{outcome=\"abandoned\"} 0\n", body);
        Assert.Contains("cronotune_rounds_resolved_total{outcome=\"incorrect\"} 0\n", body);
        Assert.Contains("cronotune_skips_total 0\n", body);
        Assert.Contains("cronotune_deadline_placements_total 0\n", body);
    }

    // A batch that fails to send stays pending and is published again; it counts when it is delivered.
    [Fact]
    public async Task Metrics_DoNotCountABatchThatFailedToSend()
    {
        var (_, host, _) = await ReadyLobbyAsync();
        _publisher.OnPublish = () => throw new InvalidOperationException("SignalR unavailable");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _coordinator.StartGameAsync(host));

        Assert.Contains("cronotune_games_started_total 0\n", await MetricsTextAsync());
    }
}
