using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cronotune.Domain.Rules;

public static class TextNormaliser
{
    private static readonly Regex TrailingBracketGroup = new(@"\s*[(\[][^()\[\]]*[)\]]\s*$", RegexOptions.Compiled);

    // " - Remastered 2011", " - Radio Edit", " - Love Theme from "Top Gun"": Spotify's dash-separated
    // version suffixes. Titles where the dash is genuine are still matchable via NormaliseKeepingSuffixes.
    private static readonly Regex DashSuffix = new(@"\s+-\s+.*$", RegexOptions.Compiled);

    // " feat. Bruno Mars", " ft. Rihanna" to the end. The leading whitespace keeps "Swift" intact.
    private static readonly Regex FeaturingSegment =
        new(@"\s+(?:feat|ft)\.?\s.*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string Normalise(string text)
    {
        text = DashSuffix.Replace(text, string.Empty);
        text = FeaturingSegment.Replace(text, string.Empty);
        text = RemoveTrailingBracketGroups(text);

        return NormaliseKeepingSuffixes(text);
    }

    // Character-level normalisation only, for comparing against a title whose "suffix" is really part of it,
    // e.g. "Don't You (Forget About Me)".
    public static string NormaliseKeepingSuffixes(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);

        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue; // the accent split off "é" by FormD decomposition
            }

            if (character is '\'' or '’' or '‘' or 'ʼ')
            {
                continue; // "don't" -> "dont", so a guess typed with or without the apostrophe agrees
            }

            if (character == '&')
            {
                builder.Append(" and "); // "Simon & Garfunkel" vs a typed "Simon and Garfunkel"
                continue;
            }

            builder.Append(char.IsLetterOrDigit(character) ? character : ' ');
        }

        return RemoveLeadingThe(CollapseWhitespace(builder.ToString()));
    }

    // Only trailing groups: "(I Can't Get No) Satisfaction" is a title, "Wonderwall (Live)" is a suffix.
    private static string RemoveTrailingBracketGroups(string text)
    {
        while (true)
        {
            var stripped = TrailingBracketGroup.Replace(text, string.Empty);
            if (stripped == text || stripped.Trim().Length == 0)
            {
                return text;
            }

            text = stripped;
        }
    }

    // "The Beatles" vs a typed "Beatles". Only one leading "the", and never the whole text ("The The").
    private static string RemoveLeadingThe(string text) =>
        text.StartsWith("the ", StringComparison.Ordinal) ? text["the ".Length..] : text;

    private static string CollapseWhitespace(string text) =>
        string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
}
