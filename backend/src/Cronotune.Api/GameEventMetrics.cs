using Cronotune.Application.Game;
using Cronotune.Domain.ValueObjects;
using Prometheus;

namespace Cronotune.Api;

// Game and Round counters for Prometheus (#171), counted from the GameEvent stream as it is published, then handed on
// unchanged. Labels stay low-cardinality enums: never a player, room or Track. Per-game detail lives in Postgres.
public sealed class GameEventMetrics : IGameEventPublisher
{
    private readonly IGameEventPublisher _inner;
    private readonly Counter _gamesStarted;
    private readonly Counter _gamesEnded;
    private readonly Counter _roundsResolved;
    private readonly Counter _skips;
    private readonly Counter _deadlinePlacements;
    private readonly Counter _errors;

    public GameEventMetrics(IGameEventPublisher inner, CollectorRegistry registry)
    {
        _inner = inner;
        var factory = Metrics.WithCustomRegistry(registry);
        _gamesStarted = factory.CreateCounter("cronotune_games_started_total", "Games started.");
        _gamesEnded = factory.CreateCounter(
            "cronotune_games_ended_total", "Games ended, by outcome (finished or abandoned).", "outcome");
        _roundsResolved = factory.CreateCounter(
            "cronotune_rounds_resolved_total", "Rounds resolved, by placement outcome.", "outcome");
        _skips = factory.CreateCounter("cronotune_skips_total", "Tracks skipped with a token.");
        _deadlinePlacements = factory.CreateCounter(
            "cronotune_deadline_placements_total", "Placements the turn deadline made for the active player.");
        _errors = factory.CreateCounter("cronotune_game_errors_total", "GameErrors sent, by code.", "code");

        // Published at zero, so rates and panels have a series before the first event.
        _gamesEnded.WithLabels("finished");
        _gamesEnded.WithLabels("abandoned");
        _roundsResolved.WithLabels("correct");
        _roundsResolved.WithLabels("incorrect");
        foreach (var code in typeof(GameErrorCodes).GetFields().Select(field => (string)field.GetRawConstantValue()!))
        {
            _errors.WithLabels(code);
        }
    }

    // Counts after delivery: a batch that fails to send stays pending and is published again, and counts then.
    public async Task PublishAsync(RoomCode? roomCode, string? callerConnectionId, IReadOnlyList<GameEvent> events)
    {
        await _inner.PublishAsync(roomCode, callerConnectionId, events);
        foreach (var gameEvent in events)
        {
            switch (gameEvent)
            {
                case GameStarted:
                    _gamesStarted.Inc();
                    break;
                case GameEnded ended:
                    _gamesEnded.WithLabels(ended.Abandoned ? "abandoned" : "finished").Inc();
                    break;
                case RoundResolved resolved:
                    _roundsResolved.WithLabels(resolved.Outcome.ToString().ToLowerInvariant()).Inc();
                    if (resolved.ByDeadline)
                    {
                        _deadlinePlacements.Inc();
                    }
                    break;
                case DeadlineChanged { Skipped: true }:
                    _skips.Inc();
                    break;
                case GameError error:
                    _errors.WithLabels(error.Code).Inc(); // GameErrorCodes constants only
                    break;
            }
        }
    }
}
