using System.CommandLine;
using System.Net;
using Hitster.Tools.Csv;
using Hitster.Tools.Deezer;
using Hitster.Tools.MusicBrainz;
using Hitster.Tools.Spotify;
using Hitster.Tools.Tests.TestInfrastructure;

namespace Hitster.Tools.Tests.Commands;

public sealed class YearsCommandTests : IDisposable
{
    private static readonly string DreamsSearch = MusicBrainzClient.SearchUri("artist:\"fleetwood mac\" AND recording:\"dreams\"");
    private static readonly string ObscureSearch = MusicBrainzClient.SearchUri("artist:\"nobody\" AND recording:\"obscure song\"");

    private readonly string _directory = Directory.CreateTempSubdirectory("hitster-years-").FullName;
    private readonly StubHttpHandler _http = new();
    private readonly List<TimeSpan> _delays = [];
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    private string MatchedPath => Path.Combine(_directory, "matched.csv");

    [Fact]
    public async Task Years_TakesTheEarliestFirstReleaseOfTheSameSongByTheSameArtist_AndKeepsRowsAlreadyLookedUp()
    {
        await MatchedTracksCsv.WriteAsync(MatchedPath,
        [
            Row("dreams", "Dreams - 2004 Remaster", "Fleetwood Mac"),
            Row("obscure", "Obscure Song", "Nobody"),
            Row("done", "Already Looked Up", "Someone") with { MusicBrainzReleaseDate = "1999" },
        ], CancellationToken.None);
        _http
            .Respond(HttpMethod.Get, DreamsSearch, "", HttpStatusCode.ServiceUnavailable) // throttled once
            .Respond(HttpMethod.Get, DreamsSearch, """
                { "recordings": [
                  { "title": "Dreams", "score": 100, "first-release-date": "1988-11-21", "artist-credit": [ { "name": "Fleetwood Mac" } ] },
                  { "title": "Dreams", "score": 100, "first-release-date": "1977-02-04", "artist-credit": [ { "name": "Fleetwood Mac" } ] },
                  { "title": "Dreams", "score": 100, "first-release-date": "1975", "artist-credit": [ { "name": "The Cranberries" } ] },
                  { "title": "Dreams (Live)", "score": 95, "first-release-date": "1970", "artist-credit": [ { "name": "Fleetwood Mac" } ] },
                  { "title": "Dreams", "score": 40, "first-release-date": "1960", "artist-credit": [ { "name": "Fleetwood Mac" } ] },
                  { "title": "Dreams", "score": 100, "artist-credit": [ { "name": "Fleetwood Mac" } ] }
                ] }
                """)
            .Respond(HttpMethod.Get, ObscureSearch, """{ "recordings": [] }""");

        var exitCode = await RunAsync("years", MatchedPath);

        Assert.True(exitCode == 0, _error.ToString());
        var rows = await MatchedTracksCsv.ReadAsync(MatchedPath, CancellationToken.None);
        Assert.Equal(["1977-02-04", null, "1999"], rows.Select(row => row.MusicBrainzReleaseDate));
        Assert.DoesNotContain(_http.Requests, request => request.Uri.Contains("already", StringComparison.OrdinalIgnoreCase));
        Assert.All(_delays, wait => Assert.True(wait <= TimeSpan.FromMilliseconds(1100))); // one 503: just the paced retry
        Assert.Contains("2 of 3 have a MusicBrainz date", _output.ToString());
    }

    [Fact]
    public async Task Years_WhenMusicBrainzKeepsRefusingOneTrack_SkipsIt_AndCarriesOn()
    {
        await MatchedTracksCsv.WriteAsync(MatchedPath,
            [Row("obscure", "Obscure Song", "Nobody"), Row("dreams", "Dreams", "Fleetwood Mac")], CancellationToken.None);
        _http
            .Respond(HttpMethod.Get, ObscureSearch, "", HttpStatusCode.ServiceUnavailable)
            .Respond(HttpMethod.Get, DreamsSearch, """
                { "recordings": [ { "title": "Dreams", "score": 100, "first-release-date": "1977", "artist-credit": [ { "name": "Fleetwood Mac" } ] } ] }
                """);

        var exitCode = await RunAsync("years", MatchedPath);

        Assert.True(exitCode == 0, _error.ToString());
        var rows = await MatchedTracksCsv.ReadAsync(MatchedPath, CancellationToken.None);
        Assert.Equal([null, "1977"], rows.Select(row => row.MusicBrainzReleaseDate));
        Assert.Equal(10, _http.Requests.Count(request => request.Uri == ObscureSearch));
        Assert.True(_delays.Max() <= TimeSpan.FromSeconds(16));
        Assert.Contains("kept refusing 1", _output.ToString());
    }

    [Fact]
    public async Task Years_ReadsAMatchedFileFromBeforeTheColumnExisted()
    {
        await File.WriteAllTextAsync(MatchedPath, """
            spotify_id,title,artist,release_date,duration_ms,deezer_id,deezer_title,deezer_artist,deezer_duration_ms,deezer_release_date,match_confidence,accepted
            obscure,Obscure Song,Nobody,1999,200000,,,,,,0,false
            """);
        _http.Respond(HttpMethod.Get, ObscureSearch, """{ "recordings": [] }""");

        var exitCode = await RunAsync("years", MatchedPath);

        Assert.True(exitCode == 0, _error.ToString());
        Assert.Contains("musicbrainz_release_date", (await File.ReadAllLinesAsync(MatchedPath))[0]);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static MatchedTrack Row(string spotifyId, string title, string artist) =>
        new(spotifyId, title, artist, "2004", 200_000, 1, title, artist, 200_000, "2004", 0.99, Accepted: true);

    private Task<int> RunAsync(params string[] args)
    {
        var http = new HttpClient(_http);
        var root = SeederCommandLine.Create(
            new SpotifyAuthorizer(http, SpotifyFakes.Options(), new FakeAuthorizationCodeReceiver()),
            new SpotifyPlaylistReader(http),
            new DeezerClient(http),
            new MusicBrainzClient(http, delay: (wait, _) =>
            {
                _delays.Add(wait);
                return Task.CompletedTask;
            }),
            () => throw new InvalidOperationException("only seed uses the database"));
        return root.Parse(args).InvokeAsync(new InvocationConfiguration { Output = _output, Error = _error });
    }
}
