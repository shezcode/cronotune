using System.CommandLine;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Domain.Entities;
using Cronotune.Tools;
using Cronotune.Tools.Csv;
using Cronotune.Tools.Deezer;
using Cronotune.Tools.MusicBrainz;
using Cronotune.Tools.Spotify;
using Cronotune.Tools.Wikidata;
using Microsoft.EntityFrameworkCore;

namespace Cronotune.Api.Tests.Seeding;

// Runs the seeder's real command line against a throwaway database (spec.md §8.1 seed).
public sealed class SeedCommandTests(TestDatabase database) : IClassFixture<TestDatabase>, IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("cronotune-seed-").FullName;
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    [Fact]
    public async Task Seed_StoresEachRowWithThePolicyYear_LinksItToTheDeck_AndSkipsRowsWithNoYear()
    {
        var matched = await WriteMatchedAsync(
            Row("billie-jean", deezerReleaseDate: "2009-10-26", spotifyReleaseDate: "1982-11-30", musicBrainzReleaseDate: "1982-11-29"),
            Row("amore", deezerReleaseDate: "2015-01-01", spotifyReleaseDate: "2009", musicBrainzReleaseDate: "1953"), // both compilations
            Row("no-musicbrainz", deezerReleaseDate: "1975-11-21", spotifyReleaseDate: "1975"),
            Row("wikidata", deezerReleaseDate: "2011-01-01", spotifyReleaseDate: "1975", wikidataReleaseDate: "1975-06"),
            Row("not-accepted", deezerReleaseDate: "1960-01-01", spotifyReleaseDate: "2005-05", accepted: false, musicBrainzReleaseDate: "1960"),
            Row("no-year", deezerReleaseDate: null, spotifyReleaseDate: ""));

        var exitCode = await SeedAsync(matched, "plSeed1", "Cronotune Original", "EN");

        Assert.True(exitCode == 0, _error.ToString());
        await using var context = database.CreateDbContext();
        var tracks = await context.Tracks
            .Where(t => new[] { "billie-jean", "amore", "no-musicbrainz", "wikidata", "not-accepted" }.Contains(t.SpotifyId))
            .ToDictionaryAsync(t => t.SpotifyId);
        Assert.Equal((1982, YearSource.MusicBrainz, true, 1000L), Summary(tracks["billie-jean"]));
        Assert.Equal((1953, YearSource.MusicBrainz, false, 1000L), Summary(tracks["amore"]));
        Assert.Equal((1975, YearSource.Spotify, false, 1000L), Summary(tracks["no-musicbrainz"])); // may be one compilation
        Assert.Equal((1975, YearSource.Wikidata, true, 1000L), Summary(tracks["wikidata"]));
        // A rejected candidate's id and date are not trusted: unplayable, and its date gets no vote.
        Assert.Equal((1960, YearSource.MusicBrainz, false, (long?)null), Summary(tracks["not-accepted"]));
        Assert.False(await context.Tracks.AnyAsync(t => t.SpotifyId == "no-year"));

        var deck = await context.Decks.SingleAsync(d => d.SourcePlaylistId == "plSeed1");
        Assert.Equal(("Cronotune Original", Region.EN), (deck.Name, deck.Region));
        var linked = await context.DeckTracks.Where(link => link.DeckId == deck.Id).Select(link => link.TrackId).ToListAsync();
        Assert.Equal(tracks.Values.Select(t => t.Id).Order(), linked.Order());
        Assert.Contains("no-year", _output.ToString());
    }

    [Fact]
    public async Task Seed_Twice_UpdatesTheSameRows_AdvancesUpdatedAt_AndDropsTracksNoLongerInTheFile()
    {
        var kept = Row("reseed-kept", "2001-01-01", "2001");
        var matched = await WriteMatchedAsync(kept, Row("reseed-dropped", "2002-01-01", "2002"));
        await SeedAsync(matched, "plSeed2", "First name", "ES");
        var (keptId, firstUpdatedAt) = await ReadIdAndUpdatedAtAsync("reseed-kept");

        await SeedAsync(await WriteMatchedAsync(kept with { Title = "Retitled" }), "plSeed2", "Second name", "ES");

        var (keptIdAfter, updatedAt) = await ReadIdAndUpdatedAtAsync("reseed-kept");
        Assert.Equal(keptId, keptIdAfter);
        Assert.True(updatedAt > firstUpdatedAt, $"updated_at should advance: {firstUpdatedAt:O} -> {updatedAt:O}");

        await using var context = database.CreateDbContext();
        Assert.Equal(1, await context.Tracks.CountAsync(t => t.SpotifyId == "reseed-kept"));
        Assert.Equal("Retitled", (await context.Tracks.SingleAsync(t => t.SpotifyId == "reseed-kept")).Title);
        var deck = await context.Decks.SingleAsync(d => d.SourcePlaylistId == "plSeed2");
        Assert.Equal("Second name", deck.Name);
        Assert.Equal([keptId], await context.DeckTracks.Where(link => link.DeckId == deck.Id).Select(link => link.TrackId).ToListAsync());
    }

    [Fact]
    public async Task Seed_KeepsAnAdminsManualYear()
    {
        await using (var context = database.CreateDbContext())
        {
            context.Tracks.Add(new Track
            {
                SpotifyId = "manual-year", Title = "Compilation Hit", Artist = "Someone", ReleaseYear = 1975,
                YearSource = YearSource.Manual, YearVerified = true,
            });
            await context.SaveChangesAsync();
        }

        await SeedAsync(await WriteMatchedAsync(Row("manual-year", "2004-01-01", "2004")), "plSeed3", "Deck", "EN");

        await using var check = database.CreateDbContext();
        Assert.Equal((1975, YearSource.Manual, true, 1000L), Summary(await check.Tracks.SingleAsync(t => t.SpotifyId == "manual-year")));
    }

    [Fact]
    public async Task Seed_WithACorrectionsFile_StoresItsYearsAsManual_OverridingBothSourcesAndAnEarlierCorrection()
    {
        await using (var context = database.CreateDbContext())
        {
            context.Tracks.Add(new Track
            {
                SpotifyId = "corrected-again", Title = "Title", Artist = "Artist", ReleaseYear = 1990,
                YearSource = YearSource.Manual, YearVerified = true,
            });
            await context.SaveChangesAsync();
        }

        var matched = await WriteMatchedAsync(
            Row("compilation", "2004-01-01", "2004"), // both sources wrong: no rule catches it
            Row("flagged", "1994-01-01", "2005"), // Deezer earlier: unverified until corrected
            Row("corrected-again", "2010-01-01", "2010"),
            Row("uncorrected", "2000-01-01", "2000", musicBrainzReleaseDate: "2000"));
        var corrections = WriteCorrections("""
            spotify_id,year,note
            compilation,1975,greatest-hits album year
            flagged,1977,"Baccara, original single"
            corrected-again,1984,
            not-in-this-deck,1999,another deck's track
            """);

        var exitCode = await SeedAsync(matched, "plCorrections1", "Deck", "EN", "--corrections", corrections);

        Assert.True(exitCode == 0, _error.ToString());
        await using var check = database.CreateDbContext();
        var tracks = await check.Tracks
            .Where(t => new[] { "compilation", "flagged", "corrected-again", "uncorrected" }.Contains(t.SpotifyId))
            .ToDictionaryAsync(t => t.SpotifyId);
        Assert.Equal((1975, YearSource.Manual, true, 1000L), Summary(tracks["compilation"]));
        Assert.Equal((1977, YearSource.Manual, true, 1000L), Summary(tracks["flagged"]));
        Assert.Equal((1984, YearSource.Manual, true, 1000L), Summary(tracks["corrected-again"]));
        Assert.Equal((2000, YearSource.MusicBrainz, true, 1000L), Summary(tracks["uncorrected"]));
        Assert.Contains("Took 3 years from the corrections file", _output.ToString());
    }

    [Theory]
    [InlineData("bad,nineteen77,")]
    [InlineData("bad,1977,an unquoted, comma")] // would silently drop the rest of the note
    public async Task Seed_WithAMalformedCorrectionsFile_SaysWhichLine_AndStoresNothing(string badLine)
    {
        var matched = await WriteMatchedAsync(Row("never-stored", "2000-01-01", "2000"));
        var corrections = WriteCorrections($"spotify_id,year,note\ngood,1977,\n{badLine}\n");

        var exitCode = await SeedAsync(matched, "plCorrections2", "Deck", "EN", "--corrections", corrections);

        Assert.Equal(1, exitCode);
        Assert.Contains("line 3", _error.ToString());
        await using var context = database.CreateDbContext();
        Assert.False(await context.Tracks.AnyAsync(t => t.SpotifyId == "never-stored"));
    }

    [Theory]
    [InlineData(19, 1, 0, true)] // exactly 95% of playable tracks verified
    [InlineData(18, 2, 0, false)] // 90%
    [InlineData(19, 1, 5, true)] // unplayable (and unverified) rows must not drag it to 76%
    public async Task Seed_ActivatesTheDeckOnlyPastTheThreshold_CountingPlayableTracks(
        int verified, int unverified, int unplayable, bool expectedActive)
    {
        var playlist = $"plThreshold{verified}x{unverified}x{unplayable}";
        var rows = Enumerable.Range(0, verified).Select(i => Row($"{playlist}-v{i}", "2000-01-01", "2000", musicBrainzReleaseDate: "2000"))
            .Concat(Enumerable.Range(0, unverified).Select(i => Row($"{playlist}-u{i}", "1990-01-01", "2000"))) // Deezer earlier: flagged
            .Concat(Enumerable.Range(0, unplayable).Select(i => Row($"{playlist}-x{i}", null, "2000", accepted: false)))
            .ToArray();

        await SeedAsync(await WriteMatchedAsync(rows), playlist, "Threshold deck", "EN");

        await using var context = database.CreateDbContext();
        Assert.Equal(expectedActive, (await context.Decks.SingleAsync(d => d.SourcePlaylistId == playlist)).IsActive);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static MatchedTrack Row(
        string spotifyId, string? deezerReleaseDate, string? spotifyReleaseDate, bool accepted = true, string? musicBrainzReleaseDate = null,
        string? wikidataReleaseDate = null) =>
        new(spotifyId, Title: "Title", Artist: "Artist", spotifyReleaseDate, DurationMs: 200_000,
            DeezerId: 1000, DeezerTitle: "Title", DeezerArtist: "Artist", DeezerDurationMs: 200_000, deezerReleaseDate,
            MatchConfidence: accepted ? 0.97 : 0.4, accepted)
        {
            MusicBrainzReleaseDate = musicBrainzReleaseDate,
            WikidataReleaseDate = wikidataReleaseDate,
        };

    private static (int, YearSource, bool, long?) Summary(Track track) => (track.ReleaseYear, track.YearSource, track.YearVerified, track.DeezerId);

    private async Task<string> WriteMatchedAsync(params MatchedTrack[] rows)
    {
        var path = Path.Combine(_directory, $"matched-{Guid.NewGuid():N}.csv");
        await MatchedTracksCsv.WriteAsync(path, rows, CancellationToken.None);
        return path;
    }

    private string WriteCorrections(string contents)
    {
        var path = Path.Combine(_directory, $"corrections-{Guid.NewGuid():N}.csv");
        File.WriteAllText(path, contents);
        return path;
    }

    private Task<int> SeedAsync(string matchedPath, string playlist, string deckName, string region, params string[] extra)
    {
        var http = new HttpClient();
        var root = SeederCommandLine.Create(
            new SpotifyAuthorizer(http, new SpotifyOptions(), new UnusedReceiver()),
            new SpotifyPlaylistReader(http),
            new DeezerClient(http),
            new MusicBrainzClient(http),
            new WikidataClient(http),
            database.CreateServices);
        return root.Parse(["seed", matchedPath, "--playlist", playlist, "--deck", deckName, "--region", region, .. extra])
            .InvokeAsync(new InvocationConfiguration { Output = _output, Error = _error });
    }

    private async Task<(Guid Id, DateTime UpdatedAt)> ReadIdAndUpdatedAtAsync(string spotifyId)
    {
        await using var context = database.CreateDbContext();
        var id = await context.Tracks.Where(t => t.SpotifyId == spotifyId).Select(t => t.Id).SingleAsync();
        var updatedAt = await context.Database
            .SqlQuery<DateTime>($"SELECT updated_at AS \"Value\" FROM tracks WHERE id = {id}").SingleAsync();
        return (id, updatedAt);
    }

    private sealed class UnusedReceiver : IAuthorizationCodeReceiver
    {
        public Task<AuthorizationCallback> ReceiveAsync(Uri authorizeUrl, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("seed never signs in to Spotify");
    }
}
