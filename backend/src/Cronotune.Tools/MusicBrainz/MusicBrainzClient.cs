using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Cronotune.Domain.Rules;

namespace Cronotune.Tools.MusicBrainz;

// MusicBrainz's recording search (no key), for the year a recording was first released: remasters and compilations
// are releases of the same recording, so its first-release-date is the original's (docs/adr/0006). MusicBrainz
// allows one request a second per client and wants a User-Agent naming the application. It answers 503 both to
// clients going too fast and, at random, to everyone when overloaded (a third of requests in 2026-10).
public sealed partial class MusicBrainzClient(HttpClient http, Func<TimeSpan, CancellationToken, Task>? delay = null, TimeProvider? time = null)
{
    // MusicBrainz's own 0-100 relevance, only a coarse cut: a second credited artist drops the original "Dilemma" to 82.
    // The exact title and credited-artist checks below are what reject other songs.
    public const int MinimumScore = 50;

    // One recording on two releases measures within a second or two; a radio edit or a live take is further off.
    public const int LengthToleranceMs = 10_000;

    private const int MaxAttempts = 10;
    private const int QuickRetries = 4; // overload refusals are random, so the next paced request usually gets through
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(16);
    private const string UserAgent = "CronotuneTFG/1.0 ( https://github.com/shezcode/cronotune )";

    private static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(1100);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long? _lastRequestAt;

    // The earliest release date among the recordings with this title by this artist, null when none has one. Earliest,
    // because MusicBrainz often splits one song into several recordings (single, album, video edits). One bad entry
    // could then decide it alone (a "Never Ever" promo dated 1994, three years early), so recordings of another length
    // are skipped (demos, live takes, extended mixes) and bootlegs don't count. A hit can have more than the 100 results
    // a search returns, so the original may still be missed; the vote (docs/adr/0008) catches both.
    public async Task<string?> FindFirstReleaseDateAsync(string artist, string title, int durationMs, CancellationToken cancellationToken)
    {
        var wantedTitle = TextNormaliser.Normalise(title);
        var fullTitle = TextNormaliser.NormaliseKeepingSuffixes(title);
        var wantedArtist = TextNormaliser.Normalise(artist);
        if (wantedTitle.Length == 0 || wantedArtist.Length == 0)
        {
            return null;
        }

        var query = $"artist:\"{Escape(wantedArtist)}\" AND recording:\"{Escape(wantedTitle)}\"";
        var page = await GetAsync(SearchUri(query), cancellationToken);
        return page.Recordings
            .Where(recording => recording.Score >= MinimumScore
                // Spotify's version suffix ("- 2004 Remaster") is dropped, but MusicBrainz's is kept: "Dreams (Live)"
                // is another recording. Matching the full title too keeps "Don't You (Forget About Me)".
                && TextNormaliser.NormaliseKeepingSuffixes(recording.Title ?? "") is var found
                && (found == wantedTitle || found == fullTitle)
                && (recording.ArtistCredit ?? []).Any(credit => TextNormaliser.Normalise(credit.Name) == wantedArtist)
                && (recording.Length is not { } length || Math.Abs(length - durationMs) <= LengthToleranceMs))
            .SelectMany(recording => recording.Releases is { } releases
                ? releases.Where(release => release.Status != "Bootleg").Select(release => release.Date)
                : [recording.FirstReleaseDate])
            .Where(date => date is { Length: >= 4 } && !date.StartsWith("0000", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal) // ISO dates sort as strings
            .FirstOrDefault();
    }

    public static string SearchUri(string query) =>
        $"https://musicbrainz.org/ws/2/recording?fmt=json&limit=100&query={Uri.EscapeDataString(query)}";

    private async Task<SearchPage> GetAsync(string uri, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            await PaceAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd(UserAgent);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await http.SendAsync(request, cancellationToken);

            if (response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests)
            {
                if (attempt == MaxAttempts)
                {
                    throw new SourceUnavailableException($"MusicBrainz refused {uri} {MaxAttempts} times.");
                }

                if (attempt > QuickRetries)
                {
                    // then 2, 4, 8 and 16 s, for when it really is us going too fast
                    await _delay(TimeSpan.FromSeconds(Math.Min(1 << (attempt - QuickRetries), MaxBackoff.TotalSeconds)), cancellationToken);
                }

                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new SeederException($"MusicBrainz returned {(int)response.StatusCode} for {uri}.");
            }

            return await JsonSerializer.DeserializeAsync<SearchPage>(await response.Content.ReadAsStreamAsync(cancellationToken), Json, cancellationToken)
                ?? new SearchPage([]);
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

    // Lucene's special characters, inside a quoted phrase.
    private static string Escape(string text) => LuceneSpecial().Replace(text, @"\$0");

    [GeneratedRegex(@"[+\-&|!(){}\[\]^""~*?:\\/]")]
    private static partial Regex LuceneSpecial();

    private sealed record SearchPage(List<Recording> Recordings);

    private sealed record Recording(
        string? Title,
        int Score,
        [property: JsonPropertyName("first-release-date")] string? FirstReleaseDate,
        [property: JsonPropertyName("artist-credit")] List<ArtistCredit>? ArtistCredit,
        int? Length = null,
        List<Release>? Releases = null);

    private sealed record ArtistCredit(string Name);

    private sealed record Release(string? Status, string? Date);
}
