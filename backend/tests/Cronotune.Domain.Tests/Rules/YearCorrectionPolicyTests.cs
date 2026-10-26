using Cronotune.Domain.Entities;
using Cronotune.Domain.Rules;

namespace Cronotune.Domain.Tests.Rules;

// Cases are reviewed deck tracks (docs/adr/0008), as MusicBrainz, Wikidata, Spotify, Deezer.
public class YearCorrectionPolicyTests
{
    [Theory]
    [InlineData(1997, 1997, 1997, 2001, 1997, YearSource.MusicBrainz)] // Never Ever: all but a compilation agree
    [InlineData(1979, 1979, 2012, 2011, 1979, YearSource.MusicBrainz)] // Knock On Wood: both streaming years are reissues
    [InlineData(1977, 1976, 1998, 1994, 1977, YearSource.MusicBrainz)] // Yes Sir, I Can Boogie: a year apart, MusicBrainz is trusted most
    [InlineData(1996, null, 1997, 1997, 1996, YearSource.MusicBrainz)] // Sólo Se Vive una Vez
    [InlineData(2017, 1988, 1988, 2004, 1988, YearSource.Wikidata)] // ¡Chas!: MusicBrainz only has a compilation
    [InlineData(null, 1974, 1974, 2018, 1974, YearSource.Wikidata)] // You're The First, The Last, My Everything
    [InlineData(null, 1971, 1994, 1971, 1971, YearSource.Wikidata)] // Ain't No Sunshine
    public void TwoSourcesAgreeingWithinAYear_OneOfThemMusicBrainzOrWikidata_IsVerified(
        int? musicBrainzYear, int? wikidataYear, int? spotifyYear, int? deezerYear, int expectedYear, YearSource expectedSource)
    {
        var decision = YearCorrectionPolicy.Decide(deezerYear, spotifyYear, musicBrainzYear, wikidataYear);

        Assert.Equal(new YearDecision(expectedYear, expectedSource, Verified: true), decision);
    }

    [Theory]
    [InlineData(1996, 1956, 1996, 2015, 1996, YearSource.MusicBrainz)] // Soy minero: really 1956, the agreement is a compilation
    [InlineData(1992, 1974, 1992, 1992, 1992, YearSource.MusicBrainz)] // I Will Always Love You: 1974 is Dolly Parton's
    [InlineData(1998, null, 1992, 1998, 1998, YearSource.MusicBrainz)] // Volando Voy: Spotify's earlier 1992 is right
    [InlineData(2003, 2005, 2005, 2006, 2005, YearSource.Wikidata)] // Lonely: here the early one (MusicBrainz) is wrong
    public void AnAgreementSomeSourceDatesEarlierStill_KeepsTheAgreedYear_ButIsFlagged(
        int? musicBrainzYear, int? wikidataYear, int? spotifyYear, int? deezerYear, int expectedYear, YearSource expectedSource)
    {
        var decision = YearCorrectionPolicy.Decide(deezerYear, spotifyYear, musicBrainzYear, wikidataYear);

        Assert.Equal(new YearDecision(expectedYear, expectedSource, Verified: false), decision);
    }

    [Theory]
    [InlineData(null, 1975, 2002, 1997, 1975, YearSource.Wikidata)] // I'm Not In Love: Wikidata alone, but right
    [InlineData(1961, null, 2012, 2012, 1961, YearSource.MusicBrainz)] // Tengo una Debilidad: two streaming years are one compilation
    [InlineData(null, null, 2017, 2017, 2017, YearSource.Spotify)] // More Than You Know: nothing knows originals
    [InlineData(2017, null, 1988, 2004, 1988, YearSource.Spotify)] // ¡Chas! without Wikidata: the earliest year
    [InlineData(2001, null, 1993, 1993, 1993, YearSource.Spotify)] // Campanera: really 1953, which no source has
    [InlineData(1953, null, null, null, 1953, YearSource.MusicBrainz)]
    [InlineData(null, null, null, 1990, 1990, YearSource.Deezer)]
    public void NoQualifyingAgreement_IsFlagged_WithWikidataOrElseTheEarliestYearAsTheGuess(
        int? musicBrainzYear, int? wikidataYear, int? spotifyYear, int? deezerYear, int expectedYear, YearSource expectedSource)
    {
        var decision = YearCorrectionPolicy.Decide(deezerYear, spotifyYear, musicBrainzYear, wikidataYear);

        Assert.Equal(new YearDecision(expectedYear, expectedSource, Verified: false), decision);
    }

    [Theory]
    [InlineData(2009, 1982, 1982, 1982)]
    [InlineData(1975, 2004, null, null)]
    [InlineData(null, null, null, null)]
    public void AManualYear_AlwaysWins(int? deezerYear, int? spotifyYear, int? musicBrainzYear, int? wikidataYear)
    {
        var decision = YearCorrectionPolicy.Decide(deezerYear, spotifyYear, musicBrainzYear, wikidataYear, manualYear: 1991);

        Assert.Equal(new YearDecision(1991, YearSource.Manual, Verified: true), decision);
    }

    [Fact]
    public void NoYearAtAll_IsNoDecision()
    {
        Assert.Null(YearCorrectionPolicy.Decide(deezerYear: null, spotifyYear: null, musicBrainzYear: null, wikidataYear: null));
    }
}
