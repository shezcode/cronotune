using System.CommandLine;
using System.Net;
using Cronotune.Tools.Csv;
using Cronotune.Tools.Deezer;
using Cronotune.Tools.MusicBrainz;
using Cronotune.Tools.Spotify;
using Cronotune.Tools.Tests.TestInfrastructure;
using Cronotune.Tools.Wikidata;

namespace Cronotune.Tools.Tests.Commands;

public sealed class YearsCommandTests : IDisposable
{
    private static readonly string DreamsSearch = MusicBrainzClient.SearchUri("artist:\"fleetwood mac\" AND recording:\"dreams\"");
    private static readonly string ObscureSearch = MusicBrainzClient.SearchUri("artist:\"nobody\" AND recording:\"obscure song\"");
    private static readonly string ChasSearch = MusicBrainzClient.SearchUri("artist:\"alex y christina\" AND recording:\"chas y aparezco a tu lado\"");

    private readonly string _directory = Directory.CreateTempSubdirectory("cronotune-years-").FullName;
    private readonly StubHttpHandler _http = new();
    private readonly List<TimeSpan> _delays = [];
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    private string MatchedPath => Path.Combine(_directory, "matched.csv");

    [Fact]
    public async Task Years_TakesMusicBrainzsEarliestReleaseOfTheSameRecording_AndWikidatasEarliestPublicationAsFirstPerformer_KeepingRowsAlreadyLookedUp()
    {
        await MatchedTracksCsv.WriteAsync(MatchedPath,
        [
            Row("dreams", "Dreams - 2004 Remaster", "Fleetwood Mac"),
            Row("obscure", "Obscure Song", "Nobody"),
            Row("done", "Already Looked Up", "Someone") with { MusicBrainzReleaseDate = "1999", WikidataReleaseDate = "1998" },
        ], CancellationToken.None);
        _http
            .Respond(HttpMethod.Get, DreamsSearch, "", HttpStatusCode.ServiceUnavailable) // throttled once
            .Respond(HttpMethod.Get, DreamsSearch, """
                { "recordings": [
                  { "title": "Dreams", "score": 100, "length": 257000, "artist-credit": [ { "name": "Fleetwood Mac" } ],
                    "releases": [ { "status": "Official", "date": "1988-11-21" }, { "status": "Official", "date": "1977-02-04" }, { "status": "Official" } ] },
                  { "title": "Dreams", "score": 100, "length": 258500, "artist-credit": [ { "name": "Fleetwood Mac" } ],
                    "releases": [ { "status": "Bootleg", "date": "1976" } ] },
                  { "title": "Dreams", "score": 100, "length": 420000, "artist-credit": [ { "name": "Fleetwood Mac" } ],
                    "releases": [ { "status": "Official", "date": "1975" } ] },
                  { "title": "Dreams", "score": 100, "first-release-date": "1975", "artist-credit": [ { "name": "The Cranberries" } ] },
                  { "title": "Dreams (Live)", "score": 95, "first-release-date": "1970", "artist-credit": [ { "name": "Fleetwood Mac" } ] },
                  { "title": "Dreams", "score": 40, "first-release-date": "1960", "artist-credit": [ { "name": "Fleetwood Mac" } ] }
                ] }
                """)
            .Respond(HttpMethod.Get, ObscureSearch, """{ "recordings": [] }""")
            .Respond(HttpMethod.Get, WikidataClient.FullTextSearchUri("Dreams Fleetwood Mac haswbstatement:P175"),
                """{ "query": { "search": [ { "title": "Q1" }, { "title": "Q2" }, { "title": "Q4" } ] } }""")
            .Respond(HttpMethod.Get, WikidataClient.LabelSearchUri("Dreams"), """{ "search": [ { "id": "Q1" }, { "id": "Q3" } ] }""")
            .Respond(HttpMethod.Get, WikidataClient.EntitiesUri(["Q1", "Q2", "Q4", "Q3"], withClaims: true), $$"""
                { "entities": {
                  "Q1": {{Song("Q1", "Dreams", "Q10", "+1977-02-00T00:00:00Z", "+1978-00-00T00:00:00Z")}},
                  "Q2": {{Song("Q2", "Dreams", "Q20", "+1992-09-00T00:00:00Z")}},
                  "Q4": {{Song("Q4", "Dreams", "Q30,Q10", "+1960-00-00T00:00:00Z")}},
                  "Q3": {{Song("Q3", "Rumours", "Q10", "+1977-02-04T00:00:00Z")}}
                } }
                """)
            .Respond(HttpMethod.Get, WikidataClient.EntitiesUri(["Q10", "Q20", "Q30"], withClaims: false), $$"""
                { "entities": {
                  "Q10": {{Performer("Q10", "mul", "Fleetwood Mac")}},
                  "Q20": {{Performer("Q20", "en", "The Cranberries")}},
                  "Q30": {{Performer("Q30", "en", "Someone Else")}}
                } }
                """)
            .Respond(HttpMethod.Get, WikidataClient.FullTextSearchUri("Obscure Song Nobody haswbstatement:P175"), """{ "query": { "search": [] } }""")
            .Respond(HttpMethod.Get, WikidataClient.LabelSearchUri("Obscure Song"), """{ "search": [] }""");

        var exitCode = await RunAsync("years", MatchedPath);

        Assert.True(exitCode == 0, _error.ToString());
        var rows = await MatchedTracksCsv.ReadAsync(MatchedPath, CancellationToken.None);
        Assert.Equal(["1977-02-04", null, "1999"], rows.Select(row => row.MusicBrainzReleaseDate));
        Assert.Equal(["1977-02", null, "1998"], rows.Select(row => row.WikidataReleaseDate));
        Assert.DoesNotContain(_http.Requests, request => request.Uri.Contains("already", StringComparison.OrdinalIgnoreCase));
        Assert.All(_delays, wait => Assert.True(wait <= TimeSpan.FromMilliseconds(1100))); // one 503: just the paced retry
        Assert.Contains("of 3, 2 have a MusicBrainz date and 2 a Wikidata date", _output.ToString());
    }

    [Fact]
    public async Task Years_WhenASourceKeepsRefusingOneTrack_SkipsIt_AndCarriesOn()
    {
        await MatchedTracksCsv.WriteAsync(MatchedPath,
            [Row("obscure", "Obscure Song", "Nobody"), Row("dreams", "Dreams", "Fleetwood Mac")], CancellationToken.None);
        _http
            .Respond(HttpMethod.Get, ObscureSearch, "", HttpStatusCode.ServiceUnavailable)
            .Respond(HttpMethod.Get, DreamsSearch, """
                { "recordings": [ { "title": "Dreams", "score": 100, "first-release-date": "1977", "artist-credit": [ { "name": "Fleetwood Mac" } ] } ] }
                """)
            .Respond(HttpMethod.Get, WikidataClient.FullTextSearchUri("Obscure Song Nobody haswbstatement:P175"), "", HttpStatusCode.TooManyRequests)
            .Respond(HttpMethod.Get, WikidataClient.FullTextSearchUri("Dreams Fleetwood Mac haswbstatement:P175"),
                """{ "error": { "code": "ratelimited", "info": "You've exceeded your rate limit." } }""") // a refusal with a 200
            .Respond(HttpMethod.Get, WikidataClient.FullTextSearchUri("Dreams Fleetwood Mac haswbstatement:P175"), """{ "query": { "search": [] } }""")
            .Respond(HttpMethod.Get, WikidataClient.LabelSearchUri("Dreams"), """{ "search": [] }""");

        var exitCode = await RunAsync("years", MatchedPath);

        Assert.True(exitCode == 0, _error.ToString());
        var rows = await MatchedTracksCsv.ReadAsync(MatchedPath, CancellationToken.None);
        Assert.Equal([null, "1977"], rows.Select(row => row.MusicBrainzReleaseDate));
        Assert.Equal(2, _http.Requests.Count(request => request.Uri.Contains("Dreams%20Fleetwood", StringComparison.Ordinal)));
        Assert.Equal(10, _http.Requests.Count(request => request.Uri == ObscureSearch));
        Assert.Equal(5, _http.Requests.Count(request => request.Uri.Contains("Obscure%20Song%20Nobody", StringComparison.Ordinal)));
        Assert.True(_delays.Max() <= TimeSpan.FromSeconds(16));
        Assert.Contains("2 lookups were refused", _output.ToString());
    }

    [Fact]
    public async Task Years_WithRefresh_LooksUpRowsAgain_OncePerTrackAcrossFiles_MatchingYAndAmpersandInArtists()
    {
        var chas = Row("chas", "¡Chas! Y aparezco a tu lado", "Alex Y Christina") with { MusicBrainzReleaseDate = "2017", WikidataReleaseDate = "2017" };
        var otherDeck = Path.Combine(_directory, "other.matched.csv");
        await MatchedTracksCsv.WriteAsync(MatchedPath, [chas], CancellationToken.None);
        await MatchedTracksCsv.WriteAsync(otherDeck, [chas], CancellationToken.None);
        _http
            .Respond(HttpMethod.Get, ChasSearch, """{ "recordings": [] }""")
            .Respond(HttpMethod.Get, WikidataClient.FullTextSearchUri("¡Chas! Y aparezco a tu lado Alex Y Christina haswbstatement:P175"),
                """{ "query": { "search": [ { "title": "Q5" } ] } }""")
            .Respond(HttpMethod.Get, WikidataClient.LabelSearchUri("¡Chas! Y aparezco a tu lado"), """{ "search": [] }""")
            .Respond(HttpMethod.Get, WikidataClient.EntitiesUri(["Q5"], withClaims: true),
                $$"""{ "entities": { "Q5": {{Song("Q5", "¡Chas! y aparezco a tu lado", "Q50", "+1988-00-00T00:00:00Z")}} } }""")
            .Respond(HttpMethod.Get, WikidataClient.EntitiesUri(["Q50"], withClaims: false),
                $$"""{ "entities": { "Q50": {{Performer("Q50", "es", "Álex & Christina")}} } }""");

        var exitCode = await RunAsync("years", MatchedPath, otherDeck, "--refresh");

        Assert.True(exitCode == 0, _error.ToString());
        foreach (var path in new[] { MatchedPath, otherDeck })
        {
            var row = Assert.Single(await MatchedTracksCsv.ReadAsync(path, CancellationToken.None));
            Assert.Equal((null, "1988"), (row.MusicBrainzReleaseDate, row.WikidataReleaseDate));
        }

        Assert.Single(_http.Requests, request => request.Uri == ChasSearch);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Years_WithoutRefresh_EmptyAnswersNeverEraseAnotherDecksDates(bool recordedFirst)
    {
        var otherDeck = Path.Combine(_directory, "other.matched.csv");
        var track = Row("dreams", "Dreams", "Fleetwood Mac");
        var recorded = track with { MusicBrainzReleaseDate = "1977", WikidataReleaseDate = "1977" };
        await MatchedTracksCsv.WriteAsync(MatchedPath, [track], CancellationToken.None);
        await MatchedTracksCsv.WriteAsync(otherDeck, [recorded], CancellationToken.None);
        _http
            .Respond(HttpMethod.Get, DreamsSearch, """{ "recordings": [] }""")
            .Respond(HttpMethod.Get, WikidataClient.FullTextSearchUri("Dreams Fleetwood Mac haswbstatement:P175"), """{ "query": { "search": [] } }""")
            .Respond(HttpMethod.Get, WikidataClient.LabelSearchUri("Dreams"), """{ "search": [] }""");

        var exitCode = recordedFirst
            ? await RunAsync("years", otherDeck, MatchedPath)
            : await RunAsync("years", MatchedPath, otherDeck);

        Assert.True(exitCode == 0, _error.ToString());
        Assert.Equal(recorded, Assert.Single(await MatchedTracksCsv.ReadAsync(otherDeck, CancellationToken.None)));
        Assert.Equal(recordedFirst ? recorded : track, Assert.Single(await MatchedTracksCsv.ReadAsync(MatchedPath, CancellationToken.None)));
    }

    [Fact]
    public async Task Years_WithoutRefresh_FillsOnlyMissingSourcesOnEachDeck()
    {
        var otherDeck = Path.Combine(_directory, "other.matched.csv");
        var track = Row("dreams", "Dreams", "Fleetwood Mac");
        var first = track with { WikidataReleaseDate = "1977" };
        var second = track with { MusicBrainzReleaseDate = "1977-02-04" };
        await MatchedTracksCsv.WriteAsync(MatchedPath, [first], CancellationToken.None);
        await MatchedTracksCsv.WriteAsync(otherDeck, [second], CancellationToken.None);
        _http.Respond(HttpMethod.Get, DreamsSearch, """
            { "recordings": [ { "title": "Dreams", "score": 100, "first-release-date": "1977", "artist-credit": [ { "name": "Fleetwood Mac" } ] } ] }
            """);

        var exitCode = await RunAsync("years", MatchedPath, otherDeck);

        Assert.True(exitCode == 0, _error.ToString());
        Assert.Equal(first with { MusicBrainzReleaseDate = "1977" }, Assert.Single(await MatchedTracksCsv.ReadAsync(MatchedPath, CancellationToken.None)));
        Assert.Equal(second with { WikidataReleaseDate = "1977" }, Assert.Single(await MatchedTracksCsv.ReadAsync(otherDeck, CancellationToken.None)));
        Assert.Equal(DreamsSearch, Assert.Single(_http.Requests).Uri);
    }

    [Fact]
    public async Task Years_RefusedRefresh_KeepsEachDecksOwnDate()
    {
        var otherDeck = Path.Combine(_directory, "other.matched.csv");
        var first = Row("dreams", "Dreams", "Fleetwood Mac") with { MusicBrainzReleaseDate = "1977", WikidataReleaseDate = "1977" };
        var second = first with { MusicBrainzReleaseDate = "1977-02-04" };
        await MatchedTracksCsv.WriteAsync(MatchedPath, [first], CancellationToken.None);
        await MatchedTracksCsv.WriteAsync(otherDeck, [second], CancellationToken.None);
        _http
            .Respond(HttpMethod.Get, DreamsSearch, "", HttpStatusCode.ServiceUnavailable)
            .Respond(HttpMethod.Get, WikidataClient.FullTextSearchUri("Dreams Fleetwood Mac haswbstatement:P175"), """{ "query": { "search": [] } }""")
            .Respond(HttpMethod.Get, WikidataClient.LabelSearchUri("Dreams"), """{ "search": [] }""");

        var exitCode = await RunAsync("years", MatchedPath, otherDeck, "--refresh");

        Assert.True(exitCode == 0, _error.ToString());
        Assert.Equal(first with { WikidataReleaseDate = null }, Assert.Single(await MatchedTracksCsv.ReadAsync(MatchedPath, CancellationToken.None)));
        Assert.Equal(second with { WikidataReleaseDate = null }, Assert.Single(await MatchedTracksCsv.ReadAsync(otherDeck, CancellationToken.None)));
        Assert.Equal(10, _http.Requests.Count(request => request.Uri == DreamsSearch));
        Assert.Single(_http.Requests, request => request.Uri == WikidataClient.LabelSearchUri("Dreams"));
    }

    [Fact]
    public async Task Years_ReadsAMatchedFileFromBeforeTheColumnsExisted()
    {
        await File.WriteAllTextAsync(MatchedPath, """
            spotify_id,title,artist,release_date,duration_ms,deezer_id,deezer_title,deezer_artist,deezer_duration_ms,deezer_release_date,match_confidence,accepted
            obscure,Obscure Song,Nobody,1999,200000,,,,,,0,false
            """);
        _http
            .Respond(HttpMethod.Get, ObscureSearch, """{ "recordings": [] }""")
            .Respond(HttpMethod.Get, WikidataClient.FullTextSearchUri("Obscure Song Nobody haswbstatement:P175"), """{ "query": { "search": [] } }""")
            .Respond(HttpMethod.Get, WikidataClient.LabelSearchUri("Obscure Song"), """{ "search": [] }""");

        var exitCode = await RunAsync("years", MatchedPath);

        Assert.True(exitCode == 0, _error.ToString());
        var header = (await File.ReadAllLinesAsync(MatchedPath))[0];
        Assert.Contains("musicbrainz_release_date", header);
        Assert.Contains("wikidata_release_date", header);
    }

    [Theory]
    [InlineData("Crazy In Love (feat. JAŸ-Z)", "Crazy In Love")]
    [InlineData("Dreams - 2004 Remaster", "Dreams")]
    [InlineData("Uptown Funk feat. Bruno Mars", "Uptown Funk")]
    [InlineData("(I've Had) The Time of My Life - From \"Dirty Dancing\" Soundtrack", "(I've Had) The Time of My Life")]
    public void WikidataSearchTitle_DropsVersionSuffixesAndFeaturedArtists_KeepingPunctuation(string title, string expected)
    {
        Assert.Equal(expected, WikidataClient.SearchTitle(title));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static MatchedTrack Row(string spotifyId, string title, string artist) =>
        new(spotifyId, title, artist, "2004", 257_000, 1, title, artist, 257_000, "2004", 0.99, Accepted: true);

    // performers is a comma-separated list of ids, in Wikidata's order: an older song Fleetwood Mac only covered is
    // "Q30,Q10".
    private static string Song(string id, string label, string performers, params string[] dates) => $$"""
        {
          "id": "{{id}}",
          "labels": { "en": { "language": "en", "value": "{{label}}" } },
          "claims": {
            "P175": [ {{string.Join(", ", performers.Split(',').Select(performer => $$"""{ "mainsnak": { "datavalue": { "value": { "id": "{{performer}}" } } } }"""))}} ],
            "P577": [ {{string.Join(", ", dates.Select(date => $$"""{ "mainsnak": { "datavalue": { "value": { "time": "{{date}}" } } } }"""))}},
                      { "mainsnak": { "snaktype": "somevalue" } } ]
          }
        }
        """;

    private static string Performer(string id, string language, string label) => $$"""
        { "id": "{{id}}", "labels": { "{{language}}": { "language": "{{language}}", "value": "{{label}}" } }, "aliases": {} }
        """;

    private Task<int> RunAsync(params string[] args)
    {
        var http = new HttpClient(_http);
        Task Record(TimeSpan wait, CancellationToken _)
        {
            _delays.Add(wait);
            return Task.CompletedTask;
        }

        var root = SeederCommandLine.Create(
            new SpotifyAuthorizer(http, SpotifyFakes.Options(), new FakeAuthorizationCodeReceiver()),
            new SpotifyPlaylistReader(http),
            new DeezerClient(http),
            new MusicBrainzClient(http, delay: Record),
            new WikidataClient(http, delay: Record),
            () => throw new InvalidOperationException("only seed uses the database"));
        return root.Parse(args).InvokeAsync(new InvocationConfiguration { Output = _output, Error = _error });
    }
}
