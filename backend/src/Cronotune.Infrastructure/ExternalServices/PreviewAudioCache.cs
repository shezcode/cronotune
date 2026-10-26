using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cronotune.Infrastructure.ExternalServices;

// Each preview's bytes, downloaded from Deezer once and shared by every room that draws the track within a few
// minutes (spec.md §9.3). Memory only and size-bounded: nothing is written to disk (spec.md §2, ADR-0002).
public sealed class PreviewAudioCache(IServiceScopeFactory scopes, ILogger<PreviewAudioCache> logger) : IDisposable
{
    // About 130 previews of ~500 KB.
    public const long SizeLimitBytes = 64L * 1024 * 1024;

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    // Issuance waits under the room lock, so resolving and downloading share one budget.
    private static readonly TimeSpan DownloadBudget = TimeSpan.FromSeconds(5);

    private readonly MemoryCache _audio = new(new MemoryCacheOptions { SizeLimit = SizeLimitBytes });

    // One download per track at a time: an issuance that arrives during a prefetch waits for it instead of
    // starting its own.
    private readonly ConcurrentDictionary<long, Lazy<Task<byte[]?>>> _downloads = new();

    // Null when the track has no preview. Throws what the download threw: HttpRequestException, JsonException,
    // BrokenCircuitException while Deezer's circuit is open, or OperationCanceledException past the budget. The
    // caller's token stops only its own wait, never a download another caller shares.
    public Task<byte[]?> GetAsync(long deezerId, CancellationToken cancellationToken = default)
    {
        if (_audio.TryGetValue<byte[]>(deezerId, out var audio))
            return Task.FromResult<byte[]?>(audio);

        var download = _downloads.GetOrAdd(deezerId, id => new Lazy<Task<byte[]?>>(() => DownloadAsync(id)));
        return download.Value.WaitAsync(cancellationToken);
    }

    // Warms the cache off the caller's thread, so a room lock is never held for it, and never throws: a failed or
    // wasted prefetch only means the next issuance downloads for itself. Callers may ignore the returned task.
    public Task PrefetchAsync(long deezerId) => Task.Run(async () =>
    {
        try
        {
            await GetAsync(deezerId);
        }
        catch (Exception exception)
        {
            logger.LogDebug(exception, "Could not prefetch the preview of Deezer track {DeezerId}.", deezerId);
        }
    });

    public void Dispose() => _audio.Dispose();

    private async Task<byte[]?> DownloadAsync(long deezerId)
    {
        try
        {
            // A download that finished between GetAsync's cache check and its GetOrAdd already stored the bytes.
            if (_audio.TryGetValue<byte[]>(deezerId, out var cached))
                return cached;

            using var budget = new CancellationTokenSource(DownloadBudget);
            // A prefetch outlives the hub call that started it, so it can't borrow that call's scope.
            await using var scope = scopes.CreateAsyncScope();
            var audio = await scope.ServiceProvider.GetRequiredService<DeezerPreviewResolver>()
                .DownloadAsync(deezerId, budget.Token);
            if (audio is not null)
            {
                _audio.Set(deezerId, audio, new MemoryCacheEntryOptions
                {
                    Size = audio.Length,
                    AbsoluteExpirationRelativeToNow = Lifetime,
                });
            }
            return audio;
        }
        finally
        {
            _downloads.TryRemove(deezerId, out _);
        }
    }
}
