using Cronotune.Domain.Entities;
using Cronotune.Domain.Rules;

namespace Cronotune.Domain.Tests.Rules;

public class GuessMatcherTests
{
    private static Track Song(string title, string artist) => new()
    {
        SpotifyId = "spotify-id",
        Title = title,
        Artist = artist,
        ReleaseYear = 2000,
        YearSource = YearSource.Deezer,
    };

    [Theory]
    [InlineData("Bohemian Rhapsody", "Queen", "bohemian rhapsody", "queen")]
    [InlineData("My Heart Will Go On", "Céline Dion", "my heart will go on", "celine dion")]
    [InlineData("Uptown Funk feat. Bruno Mars", "Mark Ronson", "Uptown Funk", "Mark Ronson")]
    public void IsCorrect_WhenTitleAndArtistMatchAfterNormalisation(
        string title, string artist, string guessedTitle, string guessedArtist)
    {
        Assert.True(GuessMatcher.IsCorrect(Song(title, artist), guessedTitle, guessedArtist));
    }

    [Theory]
    [InlineData("Bohemian Rhapsody", "Nirvana")] // right title, wrong artist
    [InlineData("Smells Like Teen Spirit", "Queen")] // right artist, wrong title
    public void IsCorrect_RequiresBothTitleAndArtist(string guessedTitle, string guessedArtist)
    {
        Assert.False(GuessMatcher.IsCorrect(Song("Bohemian Rhapsody", "Queen"), guessedTitle, guessedArtist));
    }

    // Allowed typos scale with the normalised answer's length: <= 4 chars exact, 5-10 chars 1, 11+ chars 2.
    [Theory]
    [InlineData("Bohemian Rhapsody", "Queen", "Bohemian Rapsody", "Queen", true)]  // 17 chars, 1 typo
    [InlineData("Bohemian Rhapsody", "Queen", "Bohemain Rapsody", "Queen", true)]  // 2 typos (a swap + a deletion)
    [InlineData("Bohemian Rhapsody", "Queen", "Bohemain Rapsodi", "Queen", false)] // 3 typos
    [InlineData("Wonderwall", "Oasis", "Wonderwal", "Oasis", true)]                // 10 chars, 1 typo
    [InlineData("Wonderwall", "Oasis", "Wondrwal", "Oasis", false)]                // 2 typos
    [InlineData("Help!", "The Beatles", "Yelp", "The Beatles", false)]             // 4 chars: exact only
    [InlineData("Bohemian Rhapsody", "Queen", "Bohemian Rhapsody", "Quen", true)]  // the artist gets the same tolerance
    public void IsCorrect_ToleratesTyposScaledToAnswerLength(
        string title, string artist, string guessedTitle, string guessedArtist, bool expected)
    {
        Assert.Equal(expected, GuessMatcher.IsCorrect(Song(title, artist), guessedTitle, guessedArtist));
    }

    [Theory]
    [InlineData("", "Queen")]
    [InlineData("Bohemian Rhapsody", "")]
    [InlineData("   ", "   ")]
    public void IsCorrect_WithABlankGuess_IsFalse(string guessedTitle, string guessedArtist)
    {
        Assert.False(GuessMatcher.IsCorrect(Song("Bohemian Rhapsody", "Queen"), guessedTitle, guessedArtist));
    }

    [Fact]
    public void IsCorrect_RejectsAGuessOverTheLengthCapBeforeNormalisingIt()
    {
        // Normalising a long crafted guess is expensive, so oversized input is rejected outright. Padding
        // would otherwise collapse away and let this match.
        var padded = "Bohemian Rhapsody" + new string(' ', 300);

        Assert.False(GuessMatcher.IsCorrect(Song("Bohemian Rhapsody", "Queen"), padded, "Queen"));
    }

    [Fact]
    public void IsCorrect_WhenATrailingBracketIsPartOfTheTitle_AcceptsTheFullTitle()
    {
        var track = Song("Don't You (Forget About Me)", "Simple Minds");

        Assert.True(GuessMatcher.IsCorrect(track, "Dont You Forget About Me", "Simple Minds"));
        Assert.True(GuessMatcher.IsCorrect(track, "Don't You", "Simple Minds"));
    }

    [Theory]
    [InlineData("Losing My Religion", "R.E.M.", "Losing My Religion", "REM")]
    [InlineData("Ob-La-Di, Ob-La-Da", "The Beatles", "Obladi Oblada", "Beatles")]
    public void IsCorrect_IgnoresSpacingLeftByPunctuation(
        string title, string artist, string guessedTitle, string guessedArtist)
    {
        Assert.True(GuessMatcher.IsCorrect(Song(title, artist), guessedTitle, guessedArtist));
    }

    [Theory]
    [InlineData("Bohemian Rhapsody - Remastered 2011", "Queen", "Bohemian Rhapsody", "Queen")]
    [InlineData("Wonderwall (Live)", "Oasis", "Wonderwall", "Oasis")]
    [InlineData("The Sound of Silence", "Simon & Garfunkel", "Sound of Silence", "Simon and Garfunkel")]
    public void IsCorrect_AppliesTheStoredTitleNormalisationRules(
        string title, string artist, string guessedTitle, string guessedArtist)
    {
        Assert.True(GuessMatcher.IsCorrect(Song(title, artist), guessedTitle, guessedArtist));
    }
}
