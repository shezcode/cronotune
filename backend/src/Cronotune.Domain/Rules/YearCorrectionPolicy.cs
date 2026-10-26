using Cronotune.Domain.Entities;

namespace Cronotune.Domain.Rules;

// spec.md §8.3 as amended by docs/adr/0008: which release year a track gets, where it came from, and whether a
// human still needs to check it. Each source can be wrong on its own, so the sources vote.
public static class YearCorrectionPolicy
{
    // Release dates drift by a few months between territories; more than this is a different release.
    private const int AgreementToleranceYears = 1;

    public static YearDecision? Decide(int? deezerYear, int? spotifyYear, int? musicBrainzYear, int? wikidataYear, int? manualYear = null)
    {
        if (manualYear is { } manual)
        {
            return new YearDecision(manual, YearSource.Manual, Verified: true); // a human's correction wins over all
        }

        // In order of trust. MusicBrainz dates the recording's first release and Wikidata the song's publication; Spotify
        // and Deezer date the release they carry, often a remaster or compilation.
        List<(YearSource Source, int Year)> votes =
        [
            .. new[] { (YearSource.MusicBrainz, musicBrainzYear), (YearSource.Wikidata, wikidataYear), (YearSource.Spotify, spotifyYear), (YearSource.Deezer, deezerYear) }
                .Where(vote => vote.Item2 is not null)
                .Select(vote => (vote.Item1, vote.Item2!.Value)),
        ];
        if (votes.Count == 0)
        {
            return null;
        }

        // The earliest year two sources agree on, as long as one of them knows originals: Spotify and Deezer agreeing
        // alone may be the same compilation. Earliest, because reissues only ever date later. Within the group, the
        // most trusted source gives the year.
        foreach (var (_, anchor) in votes.OrderBy(vote => vote.Year))
        {
            var group = votes.Where(vote => Agrees(anchor, vote.Year)).ToList();
            if (group.Count >= 2 && group.Any(vote => vote.Source is YearSource.MusicBrainz or YearSource.Wikidata))
            {
                // A source dating it earlier still is either right (MusicBrainz and Spotify carrying the same compilation of
                // a 1956 song Wikidata knows) or dating another song (the original of a cover): a human tells which.
                var contradicted = votes.Any(vote => vote.Year < anchor - AgreementToleranceYears);
                return new YearDecision(group[0].Year, group[0].Source, Verified: !contradicted);
            }
        }

        // No agreement, so a human checks. Wikidata's year is the best guess (it was never wrong by more than a year
        // in the reviewed sample); without it, the earliest year.
        var (source, year) = wikidataYear is { } wikidata ? (YearSource.Wikidata, wikidata) : votes.MinBy(vote => vote.Year);
        return new YearDecision(year, source, Verified: false);
    }

    private static bool Agrees(int year, int other) => Math.Abs(year - other) <= AgreementToleranceYears;
}

public sealed record YearDecision(int Year, YearSource Source, bool Verified);
