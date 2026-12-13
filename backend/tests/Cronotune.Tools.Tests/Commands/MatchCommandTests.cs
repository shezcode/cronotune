using System.CommandLine;
using System.Globalization;
using System.Net;
using CsvHelper;
using Cronotune.Tools.Csv;
using Cronotune.Tools.Deezer;
using Cronotune.Tools.MusicBrainz;
using Cronotune.Tools.Spotify;
using Cronotune.Tools.Wikidata;
using Cronotune.Tools.Tests.TestInfrastructure;

namespace Cronotune.Tools.Tests.Commands;

public sealed class MatchCommandTests : IDisposable
{
    private const string QueenSearch = "https://api.deezer.com/search?q=queen%20bohemian%20rhapsody&limit=10";
    private const string ObscureSearch = "https://api.deezer.com/search?q=nobody%20obscure%20song&limit=10";
    private const string MissingSearch = "https://api.deezer.com/search?q=ghost%20never%20released&limit=10";
    private const string QuotaExceeded = """{ "error": { "type": "Exception", "message": "Quota limit exceeded", "code": 4 } }""";

    private readonly string _directory = Directory.CreateTempSubdirectory("cronotune-match-").FullName;
    private readonly StubHttpHandler _http = new();
    private readonly List<TimeSpan> _delays = [];
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    [Fact]
    public async Task Match_AcceptsTheStudioRecording_FlagsAWeakCandidateForReview_AndRecordsMisses()
    {
        var scraped = await WriteScrapedAsync(
            new ScrapedTrack("4u7EnebtmKWzUH433cf5Qv", "Bohemian Rhapsody - Remastered 2011", "Queen", "1975-10-31", 354_320),
            new ScrapedTrack("obscure1", "Obscure Song", "Nobody", "1999", 200_000),
            new ScrapedTrack("ghost1", "Never Released", "Ghost", "2001-01-01", 180_000));
        _http
            .Respond(HttpMethod.Get, QueenSearch, $$"""
                { "total": 3, "data": [
                  {{Candidate(4092342471, "Bohemian Rhapsody (Live At Wembley Stadium / July 1986)", "Queen", 351, 500_000)}},
                  {{Candidate(85775593, "Bohemian Rhapsody", "The Backing Track Collective", 354, 1_000)}},
                  {{Candidate(4091937401, "Bohemian Rhapsody", "Queen", 354, 900_000)}}
                ] }
                """)
            .Respond(HttpMethod.Get, "https://api.deezer.com/track/4091937401", """{ "id": 4091937401, "release_date": "1975-10-31" }""")
            .Respond(HttpMethod.Get, ObscureSearch, $$"""{ "total": 1, "data": [ {{Candidate(777, "Obscure Songs Vol. 2", "Nobodies", 250, 10)}} ] }""")
            .Respond(HttpMethod.Get, "https://api.deezer.com/track/777", """{ "id": 777, "release_date": "0000-00-00" }""")
            .Respond(HttpMethod.Get, MissingSearch, """{ "total": 0, "data": [] }""");

        var exitCode = await RunAsync("match", scraped, "--out", MatchedPath);

        Assert.True(exitCode == 0, _error.ToString());
        var rows = await ReadMatchedAsync();
        Assert.Equal(["4u7EnebtmKWzUH433cf5Qv", "obscure1", "ghost1"], rows.Select(row => row["spotify_id"]));

        var queen = rows[0];
        Assert.Equal(("Bohemian Rhapsody - Remastered 2011", "Queen", "1975-10-31", "354320"),
            (queen["title"], queen["artist"], queen["release_date"], queen["duration_ms"]));
        Assert.Equal(("4091937401", "Bohemian Rhapsody", "Queen", "354000", "1975-10-31", "true"),
            (queen["deezer_id"], queen["deezer_title"], queen["deezer_artist"], queen["deezer_duration_ms"], queen["deezer_release_date"], queen["accepted"]));
        Assert.InRange(Confidence(queen), 0.95, 1.0);

        // Weak: the best candidate is kept for the reviewer, but not accepted. Deezer's "no date" placeholder is dropped.
        var obscure = rows[1];
        Assert.Equal(("777", "false", ""), (obscure["deezer_id"], obscure["accepted"], obscure["deezer_release_date"]));
        Assert.InRange(Confidence(obscure), 0.0, 0.85);

        var ghost = rows[2];
        Assert.Equal(("", "false", "0"), (ghost["deezer_id"], ghost["accepted"], ghost["match_confidence"]));

        Assert.Contains("1 accepted, 1 to review, 1 not found", _output.ToString());
    }

    [Fact]
    public async Task Match_OnRerun_KeepsTheReviewedRecordingAndSourceDatesInTheNewPlaylistOrder()
    {
        var reviewed = new MatchedTrack("obscure1", "Old title", "Nobody", "1999", 200_000,
            777, "Obscure Songs Vol. 2", "Nobodies", 250_000, "1998-12", 0.41, true)
        {
            MusicBrainzReleaseDate = "1997-11-03",
            WikidataReleaseDate = "1997",
        };
        await MatchedTracksCsv.WriteAsync(MatchedPath, [reviewed, reviewed with { SpotifyId = "removed" }], CancellationToken.None);
        var scraped = await WriteScrapedAsync(
            new ScrapedTrack("ghost1", "Never Released", "Ghost", "2001", 180_000),
            new ScrapedTrack("obscure1", "Obscure Song", "Nobody", "1999-08", 200_100));
        _http.Respond(HttpMethod.Get, MissingSearch, """{ "total": 0, "data": [] }""")
            .Respond(HttpMethod.Get, ObscureSearch, """{ "total": 0, "data": [] }""");

        var exitCode = await RunAsync("match", scraped, "--out", MatchedPath);

        Assert.True(exitCode == 0, _error.ToString());
        var rows = await MatchedTracksCsv.ReadAsync(MatchedPath, CancellationToken.None);
        Assert.Equal(["ghost1", "obscure1"], rows.Select(row => row.SpotifyId));
        Assert.Null(rows[0].MusicBrainzReleaseDate);
        Assert.Null(rows[0].WikidataReleaseDate);
        Assert.Equal(reviewed with { Title = "Obscure Song", ReleaseDate = "1999-08", DurationMs = 200_100 }, rows[1]);
        Assert.Equal(MissingSearch, Assert.Single(_http.Requests).Uri);
        Assert.Contains("1 accepted, 0 to review, 1 not found", _output.ToString());
    }

    [Fact]
    public async Task Match_OnRerun_RetriesUnacceptedMatchesWithoutLosingTheYearsAlreadyLookedUp()
    {
        var previous = new MatchedTrack("queen", "Bohemian Rhapsody", "Queen", "1975", 354_000,
            null, null, null, null, null, 0, false) { MusicBrainzReleaseDate = "1975-10" };
        await MatchedTracksCsv.WriteAsync(MatchedPath, [previous], CancellationToken.None);
        var scraped = await WriteScrapedAsync(new ScrapedTrack("queen", "Bohemian Rhapsody", "Queen", "1975", 354_000));
        _http.Respond(HttpMethod.Get, QueenSearch, $$"""{ "total": 1, "data": [ {{Candidate(123, "Bohemian Rhapsody", "Queen", 354, 1)}} ] }""")
            .Respond(HttpMethod.Get, "https://api.deezer.com/track/123", """{ "release_date": "1975-10-31" }""");

        var exitCode = await RunAsync("match", scraped, "--out", MatchedPath);

        Assert.True(exitCode == 0, _error.ToString());
        var row = Assert.Single(await MatchedTracksCsv.ReadAsync(MatchedPath, CancellationToken.None));
        Assert.True(row.Accepted);
        Assert.Equal(123, row.DeezerId);
        Assert.Equal("1975-10-31", row.DeezerReleaseDate);
        Assert.Equal("1975-10", row.MusicBrainzReleaseDate);
        Assert.Null(row.WikidataReleaseDate);
    }

    [Fact]
    public async Task Match_OnRerun_KeepsEachOccurrenceOfARepeatedTrack()
    {
        var first = new MatchedTrack("obscure1", "Obscure Song", "Nobody", "1999", 200_000,
            777, "Obscure Song", "Nobody", 200_000, "1999", 0.9, true);
        var second = first with { DeezerId = 888, WikidataReleaseDate = "1998" };
        await MatchedTracksCsv.WriteAsync(MatchedPath, [first, second], CancellationToken.None);
        var track = new ScrapedTrack("obscure1", "Obscure Song", "Nobody", "1999", 200_000);
        var scraped = await WriteScrapedAsync(track, track);
        _http.Respond(HttpMethod.Get, ObscureSearch, """{ "total": 0, "data": [] }""");

        var exitCode = await RunAsync("match", scraped, "--out", MatchedPath);

        Assert.True(exitCode == 0, _error.ToString());
        Assert.Equal([first, second], await MatchedTracksCsv.ReadAsync(MatchedPath, CancellationToken.None));
    }

    [Fact]
    public async Task Match_OnRerun_LeavesAnUnreadableMatchFileAlone()
    {
        var scraped = await WriteScrapedAsync(new ScrapedTrack("ghost1", "Never Released", "Ghost", "2001", 180_000));
        const string invalid = "spotify_id,title\nghost1,Never Released\n";
        await File.WriteAllTextAsync(MatchedPath, invalid);
        _http.Respond(HttpMethod.Get, MissingSearch, """{ "total": 0, "data": [] }""");

        var exitCode = await RunAsync("match", scraped, "--out", MatchedPath);

        Assert.Equal(1, exitCode);
        Assert.Contains("not a matched tracks CSV", _error.ToString());
        Assert.Equal(invalid, await File.ReadAllTextAsync(MatchedPath));
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Match_WhenDeezerThrottles_BacksOffAndRetriesInsteadOfFailing()
    {
        var scraped = await WriteScrapedAsync(new ScrapedTrack("ghost1", "Never Released", "Ghost", "2001", 180_000));
        _http
            .Respond(HttpMethod.Get, MissingSearch, QuotaExceeded) // Deezer's throttle: HTTP 200 with error code 4
            .Respond(HttpMethod.Get, MissingSearch, "{}", HttpStatusCode.TooManyRequests)
            .Respond(HttpMethod.Get, MissingSearch, """{ "total": 0, "data": [] }""");

        var exitCode = await RunAsync("match", scraped, "--out", MatchedPath);

        Assert.True(exitCode == 0, _error.ToString());
        Assert.Equal(3, _http.Requests.Count);
        Assert.Contains(TimeSpan.FromSeconds(1), _delays);
        Assert.Contains(TimeSpan.FromSeconds(2), _delays);
        Assert.Single(await ReadMatchedAsync());
    }

    [Fact]
    public async Task Match_WhenDeezerKeepsThrottling_GivesUpWithAMessage()
    {
        var scraped = await WriteScrapedAsync(new ScrapedTrack("ghost1", "Never Released", "Ghost", "2001", 180_000));
        _http.Respond(HttpMethod.Get, MissingSearch, QuotaExceeded);

        var exitCode = await RunAsync("match", scraped, "--out", MatchedPath);

        Assert.Equal(1, exitCode);
        Assert.Contains("Quota limit exceeded", _error.ToString());
        Assert.False(File.Exists(MatchedPath));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string MatchedPath => Path.Combine(_directory, "matched.csv");

    private async Task<string> WriteScrapedAsync(params ScrapedTrack[] tracks)
    {
        var path = Path.Combine(_directory, "pl1.csv");
        await ScrapedTracksCsv.WriteAsync(path, tracks, CancellationToken.None);
        return path;
    }

    private async Task<List<IDictionary<string, object>>> ReadMatchedAsync()
    {
        using var reader = new StreamReader(MatchedPath);
        using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
        return await csv.GetRecordsAsync<dynamic>().Select(row => (IDictionary<string, object>)row).ToListAsync();
    }

    private static double Confidence(IDictionary<string, object> row) =>
        double.Parse((string)row["match_confidence"], CultureInfo.InvariantCulture);

    private Task<int> RunAsync(params string[] args)
    {
        var http = new HttpClient(_http);
        var root = SeederCommandLine.Create(
            new SpotifyAuthorizer(http, SpotifyFakes.Options(), new FakeAuthorizationCodeReceiver()),
            new SpotifyPlaylistReader(http),
            new DeezerClient(http, delay: (wait, _) =>
            {
                _delays.Add(wait);
                return Task.CompletedTask;
            }),
            new MusicBrainzClient(http),
            new WikidataClient(http),
            () => throw new InvalidOperationException("only seed uses the database"));
        return root.Parse(args).InvokeAsync(new InvocationConfiguration { Output = _output, Error = _error });
    }

    private static string Candidate(long id, string title, string artist, int durationSeconds, int rank) => $$"""
        { "id": {{id}}, "title": "{{title}}", "title_short": "{{title}}", "duration": {{durationSeconds}}, "rank": {{rank}},
          "artist": { "id": 1, "name": "{{artist}}" }, "album": { "id": 2, "title": "Album" }, "type": "track" }
        """;
}
