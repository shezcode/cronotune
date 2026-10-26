using Cronotune.Domain.Entities;

namespace Cronotune.Domain.Rules;

public static class GuessMatcher
{
    // Guesses are free text from players. Normalising is super-linear on crafted input, so anything longer
    // than any real title or artist is rejected before it is touched.
    public const int MaxGuessLength = 200;

    // spec.md §2.3: a token needs BOTH the title and the artist.
    public static bool IsCorrect(Track track, string guessedTitle, string guessedArtist) =>
        Matches(track.Title, guessedTitle) && Matches(track.Artist, guessedArtist);

    private static bool Matches(string actual, string guessed)
    {
        if (guessed.Length > MaxGuessLength)
        {
            return false;
        }

        var guess = WithoutSpaces(TextNormaliser.Normalise(guessed));
        if (guess.Length == 0)
        {
            return false;
        }

        return AcceptedAnswers(actual).Any(answer => EditDistance(answer, guess) <= AllowedTypos(answer.Length));
    }

    // The suffix-stripped form accepts "Wonderwall" for "Wonderwall (Live)"; the unstripped form accepts the full
    // "Don't You Forget About Me" when the bracket is really part of the title.
    private static IEnumerable<string> AcceptedAnswers(string actual) =>
        new[] { TextNormaliser.Normalise(actual), TextNormaliser.NormaliseKeepingSuffixes(actual) }
            .Select(WithoutSpaces)
            .Distinct();

    // Punctuation normalises to spaces, so "R.E.M." becomes "r e m"; comparing without spaces lets "REM" match.
    private static string WithoutSpaces(string normalised) => normalised.Replace(" ", string.Empty);

    // The spec leaves the threshold open (§2.3). Short answers must be exact, since one typo can turn a
    // short name into another ("U2" / "U3"); longer answers tolerate one, then two, slips.
    private static int AllowedTypos(int answerLength) => answerLength switch
    {
        <= 4 => 0,
        <= 10 => 1,
        _ => 2,
    };

    // Optimal string alignment distance: insertions, deletions, substitutions and adjacent transpositions
    // each cost one, so "bohemain" is a single typo away from "bohemian".
    private static int EditDistance(string source, string target)
    {
        var distances = new int[source.Length + 1, target.Length + 1];

        for (var i = 0; i <= source.Length; i++)
        {
            distances[i, 0] = i;
        }

        for (var j = 0; j <= target.Length; j++)
        {
            distances[0, j] = j;
        }

        for (var i = 1; i <= source.Length; i++)
        {
            for (var j = 1; j <= target.Length; j++)
            {
                var substitutionCost = source[i - 1] == target[j - 1] ? 0 : 1;

                distances[i, j] = Math.Min(
                    Math.Min(distances[i - 1, j] + 1, distances[i, j - 1] + 1),
                    distances[i - 1, j - 1] + substitutionCost);

                if (i > 1 && j > 1 && source[i - 1] == target[j - 2] && source[i - 2] == target[j - 1])
                {
                    distances[i, j] = Math.Min(distances[i, j], distances[i - 2, j - 2] + 1);
                }
            }
        }

        return distances[source.Length, target.Length];
    }
}
