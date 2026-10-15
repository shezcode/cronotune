using System.Net.Http.Json;
using Microsoft.Extensions.Caching.Memory;

namespace Hitster.Infrastructure.ExternalServices;

public sealed class DeezerPreviewResolver(HttpClient http, IMemoryCache cache)
{
    public async Task<string?> ResolveAsync(long deezerId, CancellationToken cancellationToken = default)
    {
        var key = (typeof(DeezerPreviewResolver), deezerId);
        if (cache.TryGetValue<string>(key, out var preview))
            return preview;

        var track = await http.GetFromJsonAsync<TrackPreview>(
            $"https://api.deezer.com/track/{deezerId}", cancellationToken);
        if (!string.IsNullOrWhiteSpace(track?.Preview))
            cache.Set(key, track.Preview, TimeSpan.FromMinutes(10));
        return track?.Preview;
    }

    private sealed record TrackPreview(string? Preview);
}
