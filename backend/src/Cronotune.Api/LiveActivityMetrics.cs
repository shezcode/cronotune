using Cronotune.Application.Game;
using Prometheus;

namespace Cronotune.Api;

// Live activity for Prometheus (#170), read from the live sessions on each scrape; GameEventMetrics (#171) and
// VisitorMetrics (#172) add counters. Labels stay low-cardinality enums: never a player, room or Track. Served only to
// connections that arrived on Port, which the Dockerfile opens beside the public 8080 and nothing proxies. The local
// port, not the Host header, decides: a client can forge the header.
public static class LiveActivityMetrics
{
    public const int Port = 9091;

    public static void UseLiveActivityMetrics(this WebApplication app)
    {
        var registry = app.Services.GetRequiredService<CollectorRegistry>(); // shared with GameEventMetrics and VisitorMetrics
        var factory = Metrics.WithCustomRegistry(registry);
        var rooms = factory.CreateGauge("cronotune_rooms", "Live rooms by phase.", "phase");
        var connectedSeats = factory.CreateGauge("cronotune_connected_seats", "Seats with a live hub connection.");
        var sessions = app.Services.GetRequiredService<GameSessionRegistry>();
        // Builds GameEventMetrics and VisitorMetrics now, so their counters read zero from the first scrape.
        app.Services.GetRequiredService<IGameEventPublisher>();
        app.Services.GetRequiredService<VisitorMetrics>();

        registry.AddBeforeCollectCallback(async cancellationToken =>
        {
            int lobby = 0, inGame = 0, paused = 0, connected = 0;
            foreach (var session in sessions.Snapshot())
            {
                // Under the room's lock (Players isn't safe to read beside a mutation), without counting as activity.
                await sessions.WithSessionAsync(session.RoomCode, s =>
                {
                    if (s.Phase == GamePhase.Lobby) lobby++;
                    else if (s.IsInProgress && s.IsPaused) paused++;
                    else if (s.IsInProgress) inGame++;
                    connected += s.Players.Count(player => player.IsConnected);
                    return Task.FromResult(true);
                }, cancellationToken, recordActivity: false);
            }

            rooms.WithLabels("lobby").Set(lobby);
            rooms.WithLabels("in_game").Set(inGame);
            rooms.WithLabels("paused").Set(paused);
            connectedSeats.Set(connected);
        });

        // Branches on Connection.LocalPort and ends the request there, before authentication and authorization.
        app.UseMetricServer(Port, registry: registry);
    }
}
