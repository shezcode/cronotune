using Hitster.Domain.Entities;
using Hitster.Domain.Rules;

namespace Hitster.Domain.Tests.Rules;

public class YearCorrectionPolicyTests
{
    [Theory]
    [InlineData(1977, 1977, 2016)] // Spotify agrees
    [InlineData(1977, 2016, 1978)] // Deezer agrees, within a year
    [InlineData(1977, 1976, null)]
    [InlineData(1977, null, 1977)]
    public void MusicBrainzYear_ConfirmedByAnotherSourceWithinAYear_IsUsed_Verified(int musicBrainzYear, int? deezerYear, int? spotifyYear)
    {
        var decision = YearCorrectionPolicy.Decide(deezerYear, spotifyYear, musicBrainzYear);

        Assert.Equal(new YearDecision(musicBrainzYear, YearSource.MusicBrainz, Verified: true), decision);
    }

    [Theory]
    [InlineData(1953, 2015, 2009)] // That's Amore: both streaming services carry only a compilation
    [InlineData(1993, 2018, 2010)] // It's My Life: MusicBrainz matched an older recording of the same title
    [InlineData(1975, 2006, 1958)] // Tequila: Spotify's is the original, MusicBrainz's is wrong
    [InlineData(1953, null, null)]
    public void MusicBrainzYear_NobodyConfirms_IsStillUsed_ButFlagged(int musicBrainzYear, int? deezerYear, int? spotifyYear)
    {
        // MusicBrainz knows first releases, so its year is the best guess; with no second source a human checks.
        var decision = YearCorrectionPolicy.Decide(deezerYear, spotifyYear, musicBrainzYear);

        Assert.Equal(new YearDecision(musicBrainzYear, YearSource.MusicBrainz, Verified: false), decision);
    }

    [Theory]
    [InlineData(1975, 1975, 1975, YearSource.Deezer)] // even two agreeing streaming years can be a compilation's
    [InlineData(2009, 1982, 1982, YearSource.Spotify)]
    [InlineData(1975, 2004, 1975, YearSource.Deezer)]
    [InlineData(1993, null, 1993, YearSource.Deezer)]
    [InlineData(null, 1993, 1993, YearSource.Spotify)]
    public void NoMusicBrainzYear_TakesTheEarlierStreamingYear_Flagged(int? deezerYear, int? spotifyYear, int expectedYear, YearSource expectedSource)
    {
        var decision = YearCorrectionPolicy.Decide(deezerYear, spotifyYear, musicBrainzYear: null);

        Assert.Equal(new YearDecision(expectedYear, expectedSource, Verified: false), decision);
    }

    [Theory]
    [InlineData(2009, 1982, 1982)]
    [InlineData(1975, 2004, null)]
    [InlineData(null, null, null)]
    public void AManualYear_AlwaysWins(int? deezerYear, int? spotifyYear, int? musicBrainzYear)
    {
        var decision = YearCorrectionPolicy.Decide(deezerYear, spotifyYear, musicBrainzYear, manualYear: 1991);

        Assert.Equal(new YearDecision(1991, YearSource.Manual, Verified: true), decision);
    }

    [Fact]
    public void NoYearAtAll_IsNoDecision()
    {
        Assert.Null(YearCorrectionPolicy.Decide(deezerYear: null, spotifyYear: null, musicBrainzYear: null));
    }
}
