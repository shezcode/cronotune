using System.CommandLine;
using Cronotune.Tools.Csv;
using Cronotune.Tools.Deezer;
using Cronotune.Tools.MusicBrainz;
using Cronotune.Tools.Spotify;
using Cronotune.Tools.Tests.TestInfrastructure;
using Cronotune.Tools.Wikidata;

namespace Cronotune.Tools.Tests.Commands;

public sealed class EvaluateCommandTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("cronotune-evaluate-").FullName;
    private readonly StubHttpHandler _http = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    [Fact]
    public async Task Evaluate_ScoresTheVoteAgainstReviewedYears_SaysWhetherEachDeckWouldActivate_AndListsWhatIsLeftToReview()
    {
        var todo = Row("todo", spotify: "2001", deezer: "2001") with { Title = "Still, To Review" };
        var deckA = await WriteMatchedAsync("Deck-A",
            Row("right", spotify: "2010", musicBrainz: "1977", wikidata: "1977"),
            Row("verified-wrong", spotify: "1990", musicBrainz: "1990"),
            Row("flagged", spotify: "2001", deezer: "2001"),
            todo,
            Row("unplayable", spotify: "2001") with { Accepted = false });
        var deckB = await WriteMatchedAsync("Deck-B", todo);
        var corrections = Path.Combine(_directory, "year-corrections.csv");
        await File.WriteAllTextAsync(corrections, """
            spotify_id,year,note
            right,1977,confirmed
            verified-wrong,1985,confirmed
            flagged,1965,confirmed
            """);
        var review = Path.Combine(_directory, "year-review.csv");

        var exitCode = await RunAsync("evaluate", deckA, deckB, "--corrections", corrections, "--review-out", review);

        Assert.True(exitCode == 0, _error.ToString());
        var output = _output.ToString();
        Assert.Contains("Against 3 reviewed years:", output);
        Assert.Contains("verified 2: 1 exact, 0 a year off, 1 wrong", output);
        Assert.Contains("flagged 1, best guess 0 exact, 0 a year off, 1 wrong", output);
        Assert.Contains("verified 1990, reviewed 1985: Artist - Title (MusicBrainz 1990, Wikidata -, Spotify 1990, Deezer -)", output);
        Assert.Contains("Deck-A: 3 of 4 playable tracks year-verified, counting corrections: would be inactive.", output);
        Assert.Contains("Deck-B: 0 of 1 playable tracks year-verified, counting corrections: would be inactive.", output);
        Assert.Equal(
            """
            spotify_id,year,note
            todo,2001,"check: Artist - Still, To Review [Deck-A + Deck-B] MusicBrainz -, Wikidata -, Spotify 2001, Deezer 2001"

            """.ReplaceLineEndings(),
            (await File.ReadAllTextAsync(review)).ReplaceLineEndings());

        // The review file is in the corrections file's format, so a reviewed line can be moved straight across.
        Assert.Equal(new Dictionary<string, int> { ["todo"] = 2001 }, await YearCorrectionsCsv.ReadAsync(review, CancellationToken.None));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static MatchedTrack Row(string spotifyId, string? spotify, string? deezer = null, string? musicBrainz = null, string? wikidata = null) =>
        new(spotifyId, "Title", "Artist", spotify, 200_000, 1, "Title", "Artist", 200_000, deezer, 0.99, Accepted: true)
        {
            MusicBrainzReleaseDate = musicBrainz,
            WikidataReleaseDate = wikidata,
        };

    private async Task<string> WriteMatchedAsync(string deck, params MatchedTrack[] rows)
    {
        var path = Path.Combine(_directory, $"{deck}.matched.csv");
        await MatchedTracksCsv.WriteAsync(path, rows, CancellationToken.None);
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
}
