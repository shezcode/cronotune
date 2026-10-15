using Hitster.Application.Game;

namespace Hitster.Api.BackgroundServices;

// One shared clock loop for every room (spec.md §7.5), never a timer per turn.
public sealed class DeadlineScannerService(
    GameSessionRegistry sessions,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<DeadlineScannerService> logger) : BackgroundService
{
    private static readonly TimeSpan ScanInterval = TimeSpan.FromMilliseconds(500);

    public async Task ScanOnceAsync(CancellationToken cancellationToken = default)
    {
        foreach (var session in sessions.Snapshot())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var action = DeadlineDecision.Evaluate(
                session.Phase, session.PhaseDeadline, session.LastActivityAt, time.GetUtcNow());
            // Lobby seat clocks are read only under the lock. Other phases need work only when due.
            if (session.Phase != GamePhase.Lobby && session.PendingCompletion is null && action == DeadlineAction.None)
            {
                continue;
            }

            try
            {
                // Repositories use a scoped DbContext. A failed room gets a fresh scope on the next scan.
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<GameCoordinator>()
                    .ProcessDeadlinesAsync(session.RoomCode, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Could not scan deadlines for room {RoomCode}.", session.RoomCode);
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(ScanInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await ScanOnceAsync(stoppingToken);
        }
    }
}
