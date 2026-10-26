using Cronotune.Domain.Rules;

namespace Cronotune.Domain.Tests.Rules;

public class TextNormaliserTests
{
    [Theory]
    [InlineData("Bohemian Rhapsody", "bohemian rhapsody")]
    [InlineData("Céline Dion", "celine dion")]
    [InlineData("Mañana", "manana")]
    [InlineData("Don't Stop Me Now", "dont stop me now")]
    [InlineData("Don‘t Look Back", "dont look back")] // left single quote used as an apostrophe
    [InlineData("Rock ʼn Roll", "rock n roll")]      // modifier-letter apostrophe
    [InlineData("Ob-La-Di, Ob-La-Da", "ob la di ob la da")]
    [InlineData("  Hey   Jude!  ", "hey jude")]
    public void Normalise_LowercasesStripsAccentsAndPunctuationAndCollapsesWhitespace(string input, string expected)
    {
        Assert.Equal(expected, TextNormaliser.Normalise(input));
    }

    [Theory]
    [InlineData("Wonderwall (Live)", "wonderwall")]
    [InlineData("Get Lucky (feat. Pharrell Williams)", "get lucky")]
    [InlineData("Imagine [Remastered]", "imagine")]
    [InlineData("Heroes (Live) (2017 Remaster)", "heroes")]
    [InlineData("(I Can't Get No) Satisfaction", "i cant get no satisfaction")] // a leading bracket is the title
    public void Normalise_RemovesTrailingBracketedSuffixesOnly(string input, string expected)
    {
        Assert.Equal(expected, TextNormaliser.Normalise(input));
    }

    [Theory]
    [InlineData("Uptown Funk feat. Bruno Mars", "uptown funk")]
    [InlineData("Calvin Harris ft. Rihanna", "calvin harris")]
    [InlineData("Bohemian Rhapsody - Remastered 2011", "bohemian rhapsody")]
    [InlineData("Let It Be - 2009 Remaster", "let it be")]
    [InlineData("Wannabe - Radio Edit", "wannabe")]
    [InlineData("Take My Breath Away - Love Theme from \"Top Gun\"", "take my breath away")]
    [InlineData("Taylor Swift", "taylor swift")] // "ft" inside a word is not a featuring marker
    public void Normalise_RemovesFeaturingSegmentsAndDashSuffixes(string input, string expected)
    {
        Assert.Equal(expected, TextNormaliser.Normalise(input));
    }

    [Theory]
    [InlineData("Simon & Garfunkel", "simon and garfunkel")]
    [InlineData("Simon and Garfunkel", "simon and garfunkel")]
    public void Normalise_SpellsOutAmpersandsSoTheyMatchTheWordAnd(string input, string expected)
    {
        Assert.Equal(expected, TextNormaliser.Normalise(input));
    }

    [Theory]
    [InlineData("The Beatles", "beatles")]
    [InlineData("The The", "the")]            // only one leading "the" goes
    [InlineData("Theatre of Hate", "theatre of hate")] // "the" must be a whole word
    public void Normalise_DropsALeadingThe(string input, string expected)
    {
        Assert.Equal(expected, TextNormaliser.Normalise(input));
    }
}
