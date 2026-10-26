using Cronotune.Application.Game;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Api.BackgroundServices;

// One shared clock loop for every room (spec.md §7.5), never a timer per turn.
public sealed class DeadlineScannerService(
    GameSessionRegistry sessions,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<DeadlineScannerService> logger) : BackgroundService
{
    private static readonly TimeSpan ScanInterval = TimeSpan.FromMilliseconds(500);
    private readonly object _scanGate = new();
    private readonly Dictionary<RoomCode, Task> _inFlight = [];

    // Explicit scans await their work, which also gives tests a deterministic completion boundary.
    public Task ScanOnceAsync(CancellationToken cancellationToken = default) =>
        Task.WhenAll(StartScan(cancellationToken));

    private Task[] StartScan(CancellationToken cancellationToken)
    {
        lock (_scanGate)
        {
            foreach (var roomCode in _inFlight.Where(pair => pair.Value.IsCompleted).Select(pair => pair.Key).ToArray())
                _inFlight.Remove(roomCode);

            foreach (var session in sessions.Snapshot())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_inFlight.ContainsKey(session.RoomCode))
                    continue;
                // Seat grace clocks are read under the room lock, including while no turn deadline is due. A game
                // that is over only needs the lock again to retry its completion or to be evicted.
                if (session.Phase is GamePhase.Ended or GamePhase.Abandoned && session.PendingCompletion is null
                    && DeadlineDecision.Evaluate(session.Phase, session.PhaseDeadline, session.LastActivityAt,
                        time.GetUtcNow()) != DeadlineAction.EvictOver)
                    continue;
                _inFlight.Add(session.RoomCode, ScanRoomAsync(session, cancellationToken));
            }
            return [.. _inFlight.Values];
        }
    }

    private async Task ScanRoomAsync(GameSession session, CancellationToken cancellationToken)
    {
        try
        {
            // Repositories use a scoped DbContext. Rooms run independently, each with its own scope.
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<GameCoordinator>()
                .ProcessDeadlinesAsync(session.RoomCode, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown cancels outstanding room work; the background loop drains it before scopes are disposed.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not scan deadlines for room {RoomCode}.", session.RoomCode);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(ScanInterval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                // A slow provider in one room must not prevent later ticks from servicing other rooms.
                // StartScan tracks at most one task per room, so ticks cannot queue duplicate transitions.
                StartScan(stoppingToken);
            }
        }
        finally
        {
            Task[] pending;
            lock (_scanGate)
                pending = [.. _inFlight.Values];
            await Task.WhenAll(pending);
        }
    }
}
