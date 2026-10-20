using Hitster.Domain.Entities;

namespace Hitster.Domain.Rules;

// spec.md §8.3 as amended by docs/adr/0006: which release year a track gets, where it came from, and whether a
// human still needs to check it.
public static class YearCorrectionPolicy
{
    // Release dates drift by a few months between territories; more than this is a different release.
    private const int AgreementToleranceYears = 1;

    public static YearDecision? Decide(int? deezerYear, int? spotifyYear, int? musicBrainzYear, int? manualYear = null)
    {
        if (manualYear is { } manual)
        {
            return new YearDecision(manual, YearSource.Manual, Verified: true); // a human's correction wins over all
        }

        // Spotify and Deezer date the release they carry, often a remaster or compilation; MusicBrainz dates the
        // recording's first release. It can still match the wrong recording, so it needs a second source to agree.
        if (musicBrainzYear is { } musicBrainz)
        {
            var confirmed = Agrees(musicBrainz, deezerYear) || Agrees(musicBrainz, spotifyYear);
            return new YearDecision(musicBrainz, YearSource.MusicBrainz, Verified: confirmed);
        }

        // Without MusicBrainz even two agreeing years may be a compilation's, so a human checks every one. Reissues
        // only ever report later, so the earlier year is the better guess.
        return (deezerYear, spotifyYear) switch
        {
            (null, null) => null,
            ({ } deezer, { } spotify) when spotify < deezer => new YearDecision(spotify, YearSource.Spotify, Verified: false),
            ({ } deezer, _) => new YearDecision(deezer, YearSource.Deezer, Verified: false),
            (null, { } spotify) => new YearDecision(spotify, YearSource.Spotify, Verified: false),
        };
    }

    private static bool Agrees(int year, int? other) => other is { } value && Math.Abs(year - value) <= AgreementToleranceYears;
}

public sealed record YearDecision(int Year, YearSource Source, bool Verified);
