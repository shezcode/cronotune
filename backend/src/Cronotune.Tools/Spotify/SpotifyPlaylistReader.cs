using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Cronotune.Tools.Spotify;

// Reads a playlist's tracks through GET /playlists/{id}/items (spec.md §8.1), following the next cursor.
public sealed class SpotifyPlaylistReader(HttpClient http)
{
    private const int PageSize = 50; // the endpoint's maximum since Spotify's February 2026 changes

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public async Task<PlaylistTracks> ReadAsync(string playlistId, string accessToken, CancellationToken cancellationToken = default)
    {
        var tracks = new List<ScrapedTrack>();
        var skipped = 0;
        Uri? next = new($"https://api.spotify.com/v1/playlists/{Uri.EscapeDataString(playlistId)}/items?limit={PageSize}");
        while (next is not null)
        {
            if (next.Scheme != Uri.UriSchemeHttps || next.Host != "api.spotify.com")
            {
                throw new SeederException($"Spotify's next page points off its API ({next}); refusing to send the access token there.");
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, next);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                // 403 also covers account-level refusals (e.g. the app owner lacking Premium), so show Spotify's reason.
                var reason = await ReadErrorMessageAsync(response, cancellationToken);
                throw new SeederException(
                    $"Spotify refused playlist {playlistId} (\"{reason}\"). It only lists tracks of playlists the signed-in "
                    + "account owns or collaborates on, and Development Mode apps need an owner with active Premium. "
                    + "If you own the playlist, check the Premium subscription.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new SeederException($"Spotify returned {(int)response.StatusCode} for playlist {playlistId}.");
            }

            var page = await response.Content.ReadFromJsonAsync<Page>(Json, cancellationToken)
                ?? throw new SeederException($"Spotify returned an empty page for playlist {playlistId}.");
            foreach (var entry in page.Items)
            {
                // Local files, podcast episodes and tracks removed from Spotify can't be matched to Deezer.
                if (entry is { IsLocal: false, Item: { Type: "track", Id: { } id, Artists: [var artist, ..] } track })
                {
                    tracks.Add(new ScrapedTrack(id, track.Name, artist.Name, track.Album?.ReleaseDate, track.DurationMs));
                }
                else
                {
                    skipped++;
                }
            }

            next = page.Next is null ? null : new Uri(page.Next);
        }

        return new PlaylistTracks(tracks, skipped);
    }

    private static async Task<string> ReadErrorMessageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            return JsonSerializer.Deserialize<ErrorBody>(body, Json)?.Error?.Message ?? body;
        }
        catch (JsonException)
        {
            return body;
        }
    }

    private sealed record ErrorBody(ErrorDetail? Error);

    private sealed record ErrorDetail(string? Message);

    private sealed record Page(string? Next, List<Entry> Items);

    private sealed record Entry(bool IsLocal, Item? Item);

    private sealed record Item(string? Type, string? Id, string Name, List<Artist>? Artists, Album? Album, int DurationMs);

    private sealed record Artist(string Name);

    private sealed record Album(string? ReleaseDate);
}

public sealed record PlaylistTracks(IReadOnlyList<ScrapedTrack> Tracks, int Skipped);

// One row of a scraped CSV. Artist is the primary artist only (spec.md §4.1); ReleaseDate is Spotify's album date,
// which may be just a year or a year and month.
public sealed record ScrapedTrack(string Id, string Title, string Artist, string? ReleaseDate, int DurationMs);
