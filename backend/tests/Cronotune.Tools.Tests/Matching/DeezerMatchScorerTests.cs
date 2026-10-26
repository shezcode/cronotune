using Cronotune.Tools.Deezer;
using Cronotune.Tools.Matching;
using Cronotune.Tools.Spotify;

namespace Cronotune.Tools.Tests.Matching;

public class DeezerMatchScorerTests
{
    private static readonly ScrapedTrack BohemianRhapsody =
        new("4u7EnebtmKWzUH433cf5Qv", "Bohemian Rhapsody - Remastered 2011", "Queen", "1975-10-31", 354_320);

    private static DeezerCandidate Candidate(string title = "Bohemian Rhapsody", string artist = "Queen", int durationSeconds = 354) =>
        new(Id: 1, title, artist, durationSeconds, Rank: 900_000);

    [Fact]
    public void ExactTitleArtistAndDuration_ScoresNearOne_AndIsAccepted()
    {
        var match = DeezerMatchScorer.Score(BohemianRhapsody, Candidate(title: "Bohemian Rhapsody (Remastered 2011)"));

        Assert.InRange(match.Score, 0.98, 1.0);
        Assert.True(match.IsAccepted);
    }

    [Fact]
    public void PerfectTextTwentySecondsOut_ScoresBelowTheThreshold()
    {
        var match = DeezerMatchScorer.Score(BohemianRhapsody, Candidate(durationSeconds: 374));

        Assert.True(match.Score < DeezerMatchScorer.AcceptThreshold, $"score {match.Score}");
        Assert.False(match.IsAccepted);
    }

    [Fact]
    public void PerfectTextFourSecondsOut_IsRejectedByTheDurationWindow()
    {
        var match = DeezerMatchScorer.Score(BohemianRhapsody, Candidate(durationSeconds: 358));

        Assert.False(match.IsAccepted, $"score {match.Score}"); // spec.md §8.2: within ±3 s as well as >= 0.85
    }

    [Fact]
    public void ALiveRecordingOfTheSameLength_IsRejectedWhenTheSpotifyTitleIsNotLive()
    {
        // A real Deezer result: Normalise strips the bracket, and the Wembley performance runs 351 s against 354 s.
        var live = Candidate(title: "Bohemian Rhapsody (Live At Wembley Stadium / July 1986)", durationSeconds: 351);

        var match = DeezerMatchScorer.Score(BohemianRhapsody, live);

        Assert.False(match.IsAccepted, $"score {match.Score}");
    }

    [Fact]
    public void ALiveRecording_IsAcceptedWhenTheSpotifyTitleIsLiveToo()
    {
        var spotifyLive = BohemianRhapsody with { Title = "Bohemian Rhapsody - Live at Wembley Stadium / July 1986", DurationMs = 351_000 };

        var match = DeezerMatchScorer.Score(spotifyLive, Candidate(title: "Bohemian Rhapsody (Live At Wembley Stadium / July 1986)", durationSeconds: 351));

        Assert.True(match.IsAccepted, $"score {match.Score}");
    }

    [Fact]
    public void TheRightSongByADifferentArtist_IsRejected()
    {
        var match = DeezerMatchScorer.Score(BohemianRhapsody, Candidate(artist: "The Backing Track Collective"));

        Assert.False(match.IsAccepted, $"score {match.Score}");
    }

    [Theory]
    [InlineData("martha", "marhta", 0.961)]
    [InlineData("dwayne", "duane", 0.840)]
    [InlineData("dixon", "dicksonx", 0.813)]
    [InlineData("abc", "abc", 1.0)]
    [InlineData("abc", "xyz", 0.0)]
    [InlineData("", "abc", 0.0)]
    public void JaroWinkler_MatchesTheTextbookValues(string a, string b, double expected)
    {
        Assert.Equal(expected, JaroWinkler.Similarity(a, b), precision: 3);
    }
}
