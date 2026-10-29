using Cronotune.Application.Abstractions;

namespace Cronotune.Api.BackgroundServices;

public sealed class RefreshTokenCleanupService(
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<RefreshTokenCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromDays(1), time);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IRefreshTokenStore>().PruneAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Could not prune expired refresh tokens.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
