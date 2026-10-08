using Hitster.Domain.Entities;

namespace Hitster.Domain.Rules;

// spec.md §8.3 as amended by docs/adr/0005: which release year a track gets, where it came from, and whether a
// human still needs to check it.
public static class YearCorrectionPolicy
{
    // Release dates drift by a few months between territories; more than this is a different release.
    private const int AgreementToleranceYears = 1;

    public static YearDecision? Decide(int? deezerYear, int? spotifyYear, int? manualYear = null)
    {
        if (manualYear is { } manual)
        {
            return new YearDecision(manual, YearSource.Manual, Verified: true); // a human's correction wins over both
        }

        return (deezerYear, spotifyYear) switch
        {
            (null, null) => null,
            ({ } deezer, null) => new YearDecision(deezer, YearSource.Deezer, Verified: false), // no vote to check against
            (null, { } spotify) => new YearDecision(spotify, YearSource.Spotify, Verified: false),
            ({ } deezer, { } spotify) when Math.Abs(deezer - spotify) <= AgreementToleranceYears =>
                new YearDecision(deezer, YearSource.Deezer, Verified: true),

            // Deezer often carries only a remaster or reissue, and those only ever report a later year, so Spotify's
            // earlier year is the original release.
            ({ } deezer, { } spotify) when spotify < deezer => new YearDecision(spotify, YearSource.Spotify, Verified: true),

            // Deezer earlier: still prefer the earlier year, but no reissue explains Spotify's, so a human checks.
            ({ } deezer, _) => new YearDecision(deezer, YearSource.Deezer, Verified: false),
        };
    }
}

public sealed record YearDecision(int Year, YearSource Source, bool Verified);
