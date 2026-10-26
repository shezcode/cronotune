using System.Net;
using System.Text.Json;

namespace Cronotune.Tools.Deezer;

// Deezer's public API (no key). Paced to ~5 requests a second, half Deezer's 50 per 5 s (spec.md §8.2), and retried
// with backoff when throttled. Deezer throttles with HTTP 200 and error code 4 rather than a 429; both are handled.
public sealed class DeezerClient(HttpClient http, Func<TimeSpan, CancellationToken, Task>? delay = null, TimeProvider? time = null)
{
    private const int MaxAttempts = 6; // waits 1, 2, 4, 8 and 16 s between them
    private const int QuotaExceededCode = 4;
    private const int NoDataCode = 800;

    private static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(200);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long? _lastRequestAt;

    public async Task<IReadOnlyList<DeezerCandidate>> SearchAsync(string query, CancellationToken cancellationToken)
    {
        // A plain query: the advanced artist:"…" track:"…" syntax returns nothing as of 2026-10.
        var body = await GetAsync($"https://api.deezer.com/search?q={Uri.EscapeDataString(query)}&limit=10", cancellationToken);
        var page = body?.Deserialize<SearchPage>(Json);
        return page?.Data.Select(result => new DeezerCandidate(result.Id, result.Title, result.Artist.Name, result.Duration, result.Rank)).ToList()
            ?? [];
    }

    // Null when Deezer has no date: an unknown track, or its "0000-00-00" placeholder.
    public async Task<string?> GetReleaseDateAsync(long trackId, CancellationToken cancellationToken)
    {
        var body = await GetAsync($"https://api.deezer.com/track/{trackId}", cancellationToken);
        var releaseDate = body?.Deserialize<TrackDetails>(Json)?.ReleaseDate;
        return releaseDate is null or "0000-00-00" ? null : releaseDate;
    }

    // Null for Deezer's "no data" error.
    private async Task<JsonElement?> GetAsync(string uri, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            await PaceAsync(cancellationToken);
            using var response = await http.GetAsync(uri, cancellationToken);

            JsonElement? body = null;
            if (response.StatusCode != HttpStatusCode.TooManyRequests && response.IsSuccessStatusCode)
            {
                body = (await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken))
                    .RootElement;
            }

            var error = body is { } root && root.TryGetProperty("error", out var errorElement) ? errorElement.Deserialize<DeezerError>(Json) : null;
            if (response.StatusCode == HttpStatusCode.TooManyRequests || error?.Code == QuotaExceededCode)
            {
                if (attempt == MaxAttempts)
                {
                    throw new SeederException(
                        $"Deezer kept throttling ({error?.Message ?? "HTTP 429"}) after {MaxAttempts} attempts. Wait a minute and run match again.");
                }

                await _delay(TimeSpan.FromSeconds(1 << (attempt - 1)), cancellationToken);
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new SeederException($"Deezer returned {(int)response.StatusCode} for {uri}.");
            }

            return error switch
            {
                null => body,
                { Code: NoDataCode } => null,
                _ => throw new SeederException($"Deezer error {error.Code} for {uri}: {error.Message}"),
            };
        }
    }

    private async Task PaceAsync(CancellationToken cancellationToken)
    {
        if (_lastRequestAt is { } last && MinimumInterval - _time.GetElapsedTime(last) is var wait && wait > TimeSpan.Zero)
        {
            await _delay(wait, cancellationToken);
        }

        _lastRequestAt = _time.GetTimestamp();
    }

    private sealed record SearchPage(List<SearchResult> Data);

    private sealed record SearchResult(long Id, string Title, int Duration, int Rank, ArtistRef Artist);

    private sealed record ArtistRef(string Name);

    private sealed record TrackDetails(string? ReleaseDate);

    private sealed record DeezerError(int Code, string? Message);
}

// A search result. Title is the full title, version included ("Bohemian Rhapsody (Live Aid)").
public sealed record DeezerCandidate(long Id, string Title, string Artist, int DurationSeconds, int Rank);
