using System.CommandLine;
using System.Net;
using Cronotune.Tools.Deezer;
using Cronotune.Tools.MusicBrainz;
using Cronotune.Tools.Spotify;
using Cronotune.Tools.Wikidata;
using Cronotune.Tools.Tests.TestInfrastructure;

namespace Cronotune.Tools.Tests.Commands;

public sealed class ScrapeCommandTests : IDisposable
{
    private const string FirstPage = "https://api.spotify.com/v1/playlists/pl1/items?limit=50";
    private const string SecondPage = "https://api.spotify.com/v1/playlists/pl1/items?offset=50&limit=50";

    private readonly string _directory = Directory.CreateTempSubdirectory("cronotune-scrape-").FullName;
    private readonly StubHttpHandler _http = new StubHttpHandler().WithTokenExchange();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    [Fact]
    public async Task Scrape_WritesOneCsvPerPlaylist_FollowingTheNextCursor()
    {
        var playlists = WritePlaylistsFile("""
            # Cronotune Original (my copy)
            https://open.spotify.com/playlist/pl1?si=abc123

            spotify:playlist:pl2
            """);
        _http
            .Respond(HttpMethod.Get, FirstPage, $$"""
                {
                  "next": "{{SecondPage}}",
                  "items": [
                    { "is_local": false, "item": {{Track("4u7EnebtmKWzUH433cf5Qv", "Bohemian Rhapsody - Remastered 2011", ["Queen"], "1975-10-31", 354320)}} },
                    { "is_local": false, "item": {{Track("0aym2LBJBk9DAYuHHutrIl", "Hello, \"Goodbye\"", ["The Beatles", "George Martin"], "1967-11-24", 210000)}} },
                    { "is_local": true, "item": { "type": "track", "id": null, "name": "My Demo", "artists": [], "duration_ms": 1 } },
                    { "is_local": false, "item": { "type": "episode", "id": "ep1", "name": "A Podcast", "duration_ms": 1 } },
                    { "is_local": false, "item": null }
                  ]
                }
                """)
            .Respond(HttpMethod.Get, SecondPage, $$"""
                { "next": null, "items": [ { "is_local": false, "item": {{Track("2ZMvF9vQLdM6lbiOWUm6Nb", "Macarena", ["Los Del Rio"], "1993", 252000)}} } ] }
                """)
            .Respond(HttpMethod.Get, "https://api.spotify.com/v1/playlists/pl2/items?limit=50",
                $$"""{ "next": null, "items": [ { "is_local": false, "item": {{Track("7qiZfU4dY1lWllzX7mPBI3", "Shape of You", ["Ed Sheeran"], "2017-03-03", 233712)}} } ] }""");

        var exitCode = await RunAsync("scrape", playlists);

        Assert.Equal(0, exitCode);
        Assert.Equal(
            """"
            id,title,artist,release_date,duration_ms
            4u7EnebtmKWzUH433cf5Qv,Bohemian Rhapsody - Remastered 2011,Queen,1975-10-31,354320
            0aym2LBJBk9DAYuHHutrIl,"Hello, ""Goodbye""",The Beatles,1967-11-24,210000
            2ZMvF9vQLdM6lbiOWUm6Nb,Macarena,Los Del Rio,1993,252000

            """".ReplaceLineEndings(),
            (await File.ReadAllTextAsync(Path.Combine(_directory, "pl1.csv"))).ReplaceLineEndings());
        Assert.Contains("7qiZfU4dY1lWllzX7mPBI3", await File.ReadAllTextAsync(Path.Combine(_directory, "pl2.csv")));

        // One sign-in for the whole file, and every page request carries its token.
        Assert.Single(_http.Requests, request => request.Method == HttpMethod.Post);
        Assert.All(_http.Requests.Where(request => request.Method == HttpMethod.Get),
            request => Assert.Equal($"Bearer {SpotifyFakes.AccessToken}", request.Authorization));
        Assert.Contains("pl1.csv: 3 tracks (3 skipped: local files, episodes or unavailable)", _output.ToString());
    }

    [Fact]
    public async Task Scrape_OfAPlaylistTheAccountDoesNotOwn_SaysSo()
    {
        var playlists = WritePlaylistsFile("https://open.spotify.com/playlist/pl1");
        _http.Respond(HttpMethod.Get, FirstPage, """{ "error": { "status": 403, "message": "Forbidden" } }""", HttpStatusCode.Forbidden);

        var exitCode = await RunAsync("scrape", playlists);

        Assert.Equal(1, exitCode);
        Assert.Contains("owns or collaborates on", _error.ToString());
        Assert.False(File.Exists(Path.Combine(_directory, "pl1.csv")));
    }

    [Fact]
    public async Task Scrape_RefusedBySpotify_ShowsSpotifysReason()
    {
        var playlists = WritePlaylistsFile("https://open.spotify.com/playlist/pl1");
        _http.Respond(HttpMethod.Get, FirstPage, """{ "error": { "status": 403, "message": "Active premium subscription required" } }""", HttpStatusCode.Forbidden);

        var exitCode = await RunAsync("scrape", playlists);

        Assert.Equal(1, exitCode);
        Assert.Contains("Active premium subscription required", _error.ToString());
    }

    [Fact]
    public async Task Scrape_OfALineThatIsNotAPlaylist_FailsBeforeSigningIn()
    {
        var playlists = WritePlaylistsFile("https://open.spotify.com/album/abc");

        var exitCode = await RunAsync("scrape", playlists);

        Assert.Equal(1, exitCode);
        Assert.Contains("line 1", _error.ToString());
        Assert.Empty(_http.Requests);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string WritePlaylistsFile(string contents)
    {
        var path = Path.Combine(_directory, "playlists.txt");
        File.WriteAllText(path, contents);
        return path;
    }

    private Task<int> RunAsync(params string[] args)
    {
        var http = new HttpClient(_http);
        var root = SeederCommandLine.Create(
            new SpotifyAuthorizer(http, SpotifyFakes.Options(), new FakeAuthorizationCodeReceiver()),
            new SpotifyPlaylistReader(http),
            new DeezerClient(http),
            new MusicBrainzClient(http),
            new WikidataClient(http),
            () => throw new InvalidOperationException("only seed uses the database"));
        return root.Parse(args).InvokeAsync(new InvocationConfiguration { Output = _output, Error = _error });
    }

    private static string Track(string id, string name, string[] artists, string releaseDate, int durationMs) => $$"""
        {
          "type": "track", "id": "{{id}}", "name": {{System.Text.Json.JsonSerializer.Serialize(name)}},
          "artists": [{{string.Join(", ", artists.Select(artist => $$"""{ "name": "{{artist}}" }"""))}}],
          "album": { "name": "Some Album", "release_date": "{{releaseDate}}", "release_date_precision": "day" },
          "duration_ms": {{durationMs}}, "is_local": false
        }
        """;
}
