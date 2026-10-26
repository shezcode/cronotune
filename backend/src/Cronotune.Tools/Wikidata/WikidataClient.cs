using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cronotune.Domain.Rules;

namespace Cronotune.Tools.Wikidata;

// Wikidata's API (no key), for the date a song was published (P577) by its performer (P175): the encyclopaedia's
// answer, which knows nothing of remasters or compilations (docs/adr/0008). Decks are hits, which nearly all have an
// entry. Wikimedia wants a User-Agent naming the application and serial requests; it answers 429 or 503 when busy.
public sealed partial class WikidataClient(HttpClient http, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    public const string Api = "https://www.wikidata.org/w/api.php";

    private const int MaxAttempts = 5;
    private const string UserAgent = "CronotuneTFG/1.0 (https://github.com/shezcode/cronotune)";
    private const string Languages = "en|es|mul"; // "mul" holds the label most people and bands now carry

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    // The earliest publication date among the entries titled like this song, performed by this artist; null when none.
    // Two searches, because each misses what the other finds: full text with the artist ranks "Lonely" by The Lonely
    // Island above Akon's, and the title-only label search can't find "Stayin Alive" without its apostrophe.
    public async Task<string?> FindPublicationDateAsync(string artist, string title, CancellationToken cancellationToken)
    {
        var wantedTitles = new HashSet<string> { TextNormaliser.Normalise(title), TextNormaliser.NormaliseKeepingSuffixes(title) };
        var wantedArtist = ArtistKey(artist);
        var searchTitle = SearchTitle(title);
        if (wantedArtist.Length == 0 || searchTitle.Length == 0)
        {
            return null;
        }

        using var fullText = await GetAsync(FullTextSearchUri($"{searchTitle} {artist} haswbstatement:P175"), cancellationToken);
        using var byLabel = await GetAsync(LabelSearchUri(searchTitle), cancellationToken);
        var ids = fullText.RootElement.GetProperty("query").GetProperty("search").EnumerateArray()
            .Select(hit => hit.GetProperty("title").GetString()!)
            .Concat(byLabel.RootElement.GetProperty("search").EnumerateArray().Select(hit => hit.GetProperty("id").GetString()!))
            .Distinct()
            .Take(50) // the most wbgetentities takes at once
            .ToList();
        if (ids.Count == 0)
        {
            return null;
        }

        using var entities = await GetAsync(EntitiesUri(ids, withClaims: true), cancellationToken);
        var songs = Entities(entities)
            .Where(entity => Names(entity).Any(name =>
                wantedTitles.Contains(TextNormaliser.Normalise(name)) || wantedTitles.Contains(TextNormaliser.NormaliseKeepingSuffixes(name))))
            .Select(entity => (Performers: ClaimValues(entity, "P175").Select(value => value.GetProperty("id").GetString()!).ToList(),
                Dates: ClaimValues(entity, "P577").Select(value => DateOf(value.GetProperty("time").GetString())).OfType<string>().ToList()))
            .Where(song => song.Performers.Count > 0 && song.Dates.Count > 0)
            .ToList();
        if (songs.Count == 0)
        {
            return null;
        }

        // Only the first performer: a song's entry lists everyone who recorded it, original first, but its date is the
        // original's. Whitney Houston is third on Dolly Parton's 1974 "I Will Always Love You"; her single has its own.
        using var performers = await GetAsync(EntitiesUri(songs.Select(song => song.Performers[0]).Distinct().Take(50).ToList(), withClaims: false), cancellationToken);
        var artistIds = Entities(performers)
            .Where(performer => Names(performer).Any(name => ArtistKey(name) == wantedArtist))
            .Select(performer => performer.GetProperty("id").GetString())
            .ToHashSet();
        return songs
            .Where(song => artistIds.Contains(song.Performers[0]))
            .SelectMany(song => song.Dates)
            .Order(StringComparer.Ordinal) // ISO dates sort as strings
            .FirstOrDefault();
    }

    public static string FullTextSearchUri(string search) =>
        $"{Api}?action=query&list=search&srlimit=10&format=json&srsearch={Uri.EscapeDataString(search)}";

    public static string LabelSearchUri(string title) =>
        $"{Api}?action=wbsearchentities&language=en&type=item&limit=20&format=json&search={Uri.EscapeDataString(title)}";

    public static string EntitiesUri(IReadOnlyList<string> ids, bool withClaims) =>
        $"{Api}?action=wbgetentities&format=json&languages={Uri.EscapeDataString(Languages)}"
        + $"&props={Uri.EscapeDataString(withClaims ? "labels|aliases|claims" : "labels|aliases")}&ids={Uri.EscapeDataString(string.Join('|', ids))}";

    // Spotify's title without its version suffix or featured artists, but with its punctuation: the label search
    // matches from the start of a label, so "dont speak" would miss "Don't Speak".
    public static string SearchTitle(string title) => TrailingSuffixes().Replace(title, string.Empty).Trim();

    // "Alex y Christina" is Wikidata's "Álex & Christina": the normaliser reads "&" as "and", so "y" must too.
    private static string ArtistKey(string artist) => TextNormaliser.Normalise(artist).Replace(" y ", " and ", StringComparison.Ordinal);

    // "+1977-12-13T00:00:00Z" -> "1977-12-13"; a year-only date is "+1975-00-00T…" -> "1975". BCE and year 0 are no date.
    private static string? DateOf(string? time)
    {
        if (time is not { Length: >= 11 } || time[0] != '+' || !int.TryParse(time.AsSpan(1, 4), out var year) || year == 0)
        {
            return null;
        }

        var date = time[1..11];
        return date.EndsWith("-00-00", StringComparison.Ordinal) ? date[..4]
            : date.EndsWith("-00", StringComparison.Ordinal) ? date[..7]
            : date;
    }

    private static IEnumerable<JsonElement> Entities(JsonDocument response) =>
        response.RootElement.TryGetProperty("entities", out var entities)
            ? entities.EnumerateObject().Select(entity => entity.Value).Where(entity => entity.TryGetProperty("id", out _))
            : [];

    private static IEnumerable<string> Names(JsonElement entity) =>
        (entity.TryGetProperty("labels", out var labels) ? labels.EnumerateObject().Select(label => label.Value) : [])
        .Concat(entity.TryGetProperty("aliases", out var aliases) ? aliases.EnumerateObject().SelectMany(language => language.Value.EnumerateArray()) : [])
        .Select(name => name.GetProperty("value").GetString() ?? "");

    // A claim with "no value" or "unknown value" has no datavalue.
    private static IEnumerable<JsonElement> ClaimValues(JsonElement entity, string property) =>
        entity.TryGetProperty("claims", out var claims) && claims.TryGetProperty(property, out var statements)
            ? statements.EnumerateArray()
                .Where(statement => statement.GetProperty("mainsnak").TryGetProperty("datavalue", out _))
                .Select(statement => statement.GetProperty("mainsnak").GetProperty("datavalue").GetProperty("value"))
            : [];

    private async Task<JsonDocument> GetAsync(string uri, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd(UserAgent);
            using var response = await http.SendAsync(request, cancellationToken);

            if (response.StatusCode is not (HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests))
            {
                if (!response.IsSuccessStatusCode)
                {
                    throw new SeederException($"Wikidata returned {(int)response.StatusCode} for {uri}.");
                }

                // The API also refuses with a 200 and an "error" body (ratelimited, maxlag, internal_api_error_…).
                var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
                if (!body.RootElement.TryGetProperty("error", out _))
                {
                    return body;
                }

                body.Dispose();
            }

            if (attempt == MaxAttempts)
            {
                throw new SourceUnavailableException($"Wikidata refused {uri} {MaxAttempts} times.");
            }

            await _delay(TimeSpan.FromSeconds(1 << attempt), cancellationToken); // 2, 4, 8, 16 s
        }
    }

    // " - Remastered 2011", " (feat. JAŸ-Z)", " [Live]" and everything after. A bracket opening the title is part of it:
    // "(I've Had) The Time of My Life".
    [GeneratedRegex(@"(\s+-\s+|(?<=\S)\s*[(\[]|\s+(feat|ft)\.?\s).*$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingSuffixes();
}
