using Hitster.Domain.Entities;
using Hitster.Domain.Rules;

namespace Hitster.Domain.Tests.Rules;

public class YearCorrectionPolicyTests
{
    [Theory]
    [InlineData(1975, 1975)]
    [InlineData(1975, 1976)] // within a year: release-date drift between territories, not a reissue
    [InlineData(1976, 1975)]
    public void SourcesAgreeingWithinAYear_UseDeezersYear_Verified(int deezerYear, int spotifyYear)
    {
        var decision = YearCorrectionPolicy.Decide(deezerYear, spotifyYear);

        Assert.Equal(new YearDecision(deezerYear, YearSource.Deezer, Verified: true), decision);
    }

    [Fact]
    public void DeezerReportingAReissueYear_TakesSpotifysEarlierYear_Verified()
    {
        // Billie Jean: Deezer only carries the 2009 reissue. Reissues only ever move a year later (spec.md §8.3).
        var decision = YearCorrectionPolicy.Decide(deezerYear: 2009, spotifyYear: 1982);

        Assert.Equal(new YearDecision(1982, YearSource.Spotify, Verified: true), decision);
    }

    [Fact]
    public void DeezerEarlierByMoreThanAYear_TakesDeezersYear_ButFlagsIt()
    {
        // Nothing explains Spotify being the later one, so a human checks (docs/adr/0005).
        var decision = YearCorrectionPolicy.Decide(deezerYear: 1975, spotifyYear: 2004);

        Assert.Equal(new YearDecision(1975, YearSource.Deezer, Verified: false), decision);
    }

    [Theory]
    [InlineData(2009, 1982)]
    [InlineData(1975, 2004)]
    [InlineData(null, null)]
    public void AManualYear_AlwaysWins(int? deezerYear, int? spotifyYear)
    {
        var decision = YearCorrectionPolicy.Decide(deezerYear, spotifyYear, manualYear: 1991);

        Assert.Equal(new YearDecision(1991, YearSource.Manual, Verified: true), decision);
    }

    [Fact]
    public void OnlyADeezerYear_IsUsedUnverified()
    {
        Assert.Equal(new YearDecision(1993, YearSource.Deezer, Verified: false), YearCorrectionPolicy.Decide(1993, spotifyYear: null));
    }

    [Fact]
    public void OnlyASpotifyYear_IsUsedUnverified()
    {
        Assert.Equal(new YearDecision(1993, YearSource.Spotify, Verified: false), YearCorrectionPolicy.Decide(deezerYear: null, 1993));
    }

    [Fact]
    public void NoYearAtAll_IsNoDecision()
    {
        Assert.Null(YearCorrectionPolicy.Decide(deezerYear: null, spotifyYear: null));
    }
}
