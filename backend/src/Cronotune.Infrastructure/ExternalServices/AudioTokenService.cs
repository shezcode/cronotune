using System.Text.Json;
using Cronotune.Application.Game;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Polly.CircuitBreaker;

namespace Cronotune.Infrastructure.ExternalServices;

// All rooms share the cache; the credential identifies one preview in one round, never a player.
public sealed class AudioTokenService(
    PreviewAudioCache previews, IMemoryCache cache, TimeProvider time, ILogger<AudioTokenService> logger)
    : IAudioTokenIssuer
{
    public async Task<Guid?> IssueAsync(
        long? deezerId, Guid roundId, Guid sessionId, CancellationToken cancellationToken = default)
    {
        if (deezerId is null)
            return null;

        byte[]? audio;
        try
        {
            audio = await previews.GetAsync(deezerId.Value, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or BrokenCircuitException
            || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // Deezer downtime must not prevent TurnStarted or consume the rest of a room's game loop.
            logger.LogWarning(exception, "Could not fetch audio for round {RoundId}.", roundId);
            return null;
        }
        if (audio is null)
            return null;

        // The entry holds the bytes themselves, so they outlive an eviction from the preview cache for as long as
        // the token is valid, and no more.
        var token = Guid.NewGuid();
        var entry = new AudioTokenEntry(audio, roundId, sessionId, time.GetUtcNow().AddSeconds(90));
        cache.Set((typeof(AudioTokenService), token), entry, TimeSpan.FromSeconds(90));
        return token;
    }

    public void Prefetch(long? deezerId)
    {
        if (deezerId is { } id)
            _ = previews.PrefetchAsync(id);
    }

    // Reads never extend the absolute lifetime, including when a room plays the preview repeatedly.
    public AudioTokenEntry? Find(Guid token)
    {
        var key = (typeof(AudioTokenService), token);
        if (!cache.TryGetValue<AudioTokenEntry>(key, out var entry) || entry is null)
            return null;
        if (entry.ExpiresAt > time.GetUtcNow())
            return entry;
        cache.Remove(key);
        return null;
    }
}

public sealed record AudioTokenEntry(byte[] Audio, Guid RoundId, Guid SessionId, DateTimeOffset ExpiresAt);
