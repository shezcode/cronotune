namespace Cronotune.Tools.Matching;

// Jaro-Winkler similarity (spec.md §8.2): 1 for equal strings, 0 for nothing in common, with a bonus for a shared
// prefix of up to four characters. Empty input scores 0, so an empty normalised title never matches anything.
public static class JaroWinkler
{
    private const double PrefixScale = 0.1;
    private const int MaxPrefixLength = 4;

    public static double Similarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0)
        {
            return 0;
        }

        if (a == b)
        {
            return 1;
        }

        var window = Math.Max(0, Math.Max(a.Length, b.Length) / 2 - 1);
        var aMatched = new bool[a.Length];
        var bMatched = new bool[b.Length];
        var matches = 0;
        for (var i = 0; i < a.Length; i++)
        {
            for (var j = Math.Max(0, i - window); j <= Math.Min(b.Length - 1, i + window); j++)
            {
                if (!bMatched[j] && a[i] == b[j])
                {
                    aMatched[i] = bMatched[j] = true;
                    matches++;
                    break;
                }
            }
        }

        if (matches == 0)
        {
            return 0;
        }

        var outOfOrder = 0;
        for (int i = 0, j = 0; i < a.Length; i++)
        {
            if (!aMatched[i])
            {
                continue;
            }

            while (!bMatched[j])
            {
                j++;
            }

            if (a[i] != b[j++])
            {
                outOfOrder++;
            }
        }

        var jaro = ((double)matches / a.Length + (double)matches / b.Length + (matches - outOfOrder / 2.0) / matches) / 3;

        var prefix = 0;
        while (prefix < Math.Min(MaxPrefixLength, Math.Min(a.Length, b.Length)) && a[prefix] == b[prefix])
        {
            prefix++;
        }

        return jaro + prefix * PrefixScale * (1 - jaro);
    }
}
