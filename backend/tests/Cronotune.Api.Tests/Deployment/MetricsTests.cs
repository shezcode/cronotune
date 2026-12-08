using System.Net;
using Cronotune.Api.Tests.Auth;
using Cronotune.Application.Game;
using Cronotune.Domain.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Deployment;

// /metrics (#170): Prometheus scrapes the API on its internal metrics port only. The public port, which the client's
// nginx proxies /api and /hubs to, never serves it. Labels are low-cardinality enums: never a player, room or Track.
public sealed class MetricsTests : IDisposable
{
    private readonly AuthApiFactory _factory = new() { DisableBackgroundServices = true };

    public void Dispose() => _factory.Dispose();

    private HttpClient MetricsPortClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(AuthApiFactory.LocalPortHeader, LiveActivityMetrics.Port.ToString());
        return client;
    }

    private async Task AddRoomAsync(GamePhase phase, int connectedSeats, int disconnectedSeats = 0, bool paused = false)
    {
        var registry = _factory.Services.GetRequiredService<GameSessionRegistry>();
        var session = new GameSession
        {
            RoomCode = RoomCode.Generate(), DeckId = Guid.NewGuid(), TargetCards = 10, CreatorIdentityId = Guid.NewGuid(),
        };
        Assert.True(registry.TryAdd(session));
        await registry.WithSessionAsync(session.RoomCode, s =>
        {
            for (var i = 0; i < connectedSeats + disconnectedSeats; i++)
            {
                Assert.True(s.TrySeat(Guid.NewGuid(), isGuest: true, $"P{i}", out var seat));
                if (i < connectedSeats)
                {
                    s.Attach(seat, $"connection-{i}");
                }
            }

            s.Phase = phase;
            if (paused)
            {
                s.Pause(DateTimeOffset.UtcNow);
            }

            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Gauges_CountRoomsByPhase_AndConnectedSeats()
    {
        await AddRoomAsync(GamePhase.Lobby, connectedSeats: 1, disconnectedSeats: 1);
        await AddRoomAsync(GamePhase.Lobby, connectedSeats: 0, disconnectedSeats: 1);
        await AddRoomAsync(GamePhase.AwaitingPlacement, connectedSeats: 2);
        await AddRoomAsync(GamePhase.BetweenTurns, connectedSeats: 1, disconnectedSeats: 1, paused: true);
        await AddRoomAsync(GamePhase.Ended, connectedSeats: 1);

        var body = await MetricsPortClient().GetStringAsync("/metrics");

        Assert.Contains("cronotune_rooms{phase=\"lobby\"} 2\n", body);
        Assert.Contains("cronotune_rooms{phase=\"in_game\"} 1\n", body);
        Assert.Contains("cronotune_rooms{phase=\"paused\"} 1\n", body);
        Assert.Contains("cronotune_connected_seats 5\n", body);
    }

    [Fact]
    public async Task Metrics_ReadZero_WithNoActivity()
    {
        var body = await MetricsPortClient().GetStringAsync("/metrics");

        Assert.Contains("cronotune_rooms{phase=\"in_game\"} 0\n", body);
        Assert.Contains("cronotune_connected_seats 0\n", body);
        Assert.Contains("cronotune_games_started_total 0\n", body); // #171's counters share the registry
        Assert.Contains("cronotune_guests_created_total 0\n", body); // #172's counters share the registry
        Assert.Contains("cronotune_logins_total 0\n", body);
        Assert.Contains("cronotune_registrations_total 0\n", body);
        Assert.Contains("cronotune_rooms_created_total 0\n", body);
    }

    // Whatever the Host header claims: only the port the connection arrived on counts.
    [Theory]
    [InlineData("localhost")]
    [InlineData("localhost:9091")]
    public async Task ThePublicPort_DoesNotServeMetrics(string host)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/metrics");
        request.Headers.Host = host;
        request.Headers.Add(AuthApiFactory.LocalPortHeader, "8080");

        var response = await _factory.CreateClient().SendAsync(request);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("cronotune_", await response.Content.ReadAsStringAsync());
    }
}
