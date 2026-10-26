using System.CommandLine;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Domain.Entities;
using Cronotune.Infrastructure.Persistence;
using Cronotune.Tools;
using Cronotune.Tools.Deezer;
using Cronotune.Tools.MusicBrainz;
using Cronotune.Tools.Spotify;
using Cronotune.Tools.Wikidata;

namespace Cronotune.Api.Tests.Seeding;

// Runs the seeder's real verify command against a throwaway database (spec.md §8.1 verify).
public sealed class VerifyCommandTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    [Fact]
    public async Task Verify_ReportsTheThresholdAndListsUnverifiedAndUnplayableTracks()
    {
        Track[] tracks =
        [
            NewTrack("verified1", deezerId: 1, verified: true),
            NewTrack("verified2", deezerId: 2, verified: true),
            NewTrack("verified3", deezerId: 3, verified: true),
            NewTrack("flagged", deezerId: 4, verified: false, YearSource.Deezer),
            NewTrack("unplayable", deezerId: null, verified: false, YearSource.Spotify),
        ];
        var deck = new Deck { Name = "Verify deck", Region = Region.ES, SourcePlaylistId = "plVerify", IsActive = false };
        await using (var context = database.CreateDbContext())
        {
            context.Tracks.AddRange(tracks);
            context.Tracks.Add(NewTrack("not-in-deck", deezerId: 5, verified: false));
            context.Decks.Add(deck);
            context.DeckTracks.AddRange(tracks.Select(track => new DeckTrack { DeckId = deck.Id, TrackId = track.Id }));
            await context.SaveChangesAsync();
        }

        var exitCode = await VerifyAsync(deck.Id.ToString());

        Assert.True(exitCode == 0, _error.ToString());
        var report = _output.ToString();
        Assert.Contains("Verify deck", report);
        Assert.Contains("5 tracks, 4 playable", report);
        Assert.Contains("3 of 4 playable tracks year-verified (75%)", report);
        Assert.Contains("inactive", report);
        Assert.Contains("Unverified years (1):", report);
        Assert.Contains("flagged", report);
        Assert.Contains("Missing Deezer id (1):", report);
        Assert.Contains("unplayable", report);
        Assert.DoesNotContain("verified1", report);
        Assert.DoesNotContain("not-in-deck", report);
    }

    [Theory]
    [InlineData("8f0f5a5e-0000-4000-8000-000000000000")]
    [InlineData("not-a-guid")]
    public async Task Verify_OfAnUnknownDeck_SaysSo(string deckId)
    {
        var exitCode = await VerifyAsync(deckId);

        Assert.Equal(1, exitCode);
        Assert.Contains("deck", _error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static Track NewTrack(string spotifyId, long? deezerId, bool verified, YearSource source = YearSource.Deezer) => new()
    {
        Id = Guid.NewGuid(), SpotifyId = spotifyId, DeezerId = deezerId, Title = $"{spotifyId} title", Artist = "Artist",
        ReleaseYear = 1999, YearSource = source, YearVerified = verified,
    };

    private Task<int> VerifyAsync(string deckId)
    {
        var http = new HttpClient();
        var root = SeederCommandLine.Create(
            new SpotifyAuthorizer(http, new SpotifyOptions(), new NeverSignsIn()),
            new SpotifyPlaylistReader(http),
            new DeezerClient(http),
            new MusicBrainzClient(http),
            new WikidataClient(http),
            database.CreateServices);
        return root.Parse(["verify", "--deck", deckId]).InvokeAsync(new InvocationConfiguration { Output = _output, Error = _error });
    }

    private sealed class NeverSignsIn : IAuthorizationCodeReceiver
    {
        public Task<AuthorizationCallback> ReceiveAsync(Uri authorizeUrl, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("verify never signs in to Spotify");
    }
}
