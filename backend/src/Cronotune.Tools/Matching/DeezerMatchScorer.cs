using Cronotune.Domain.Rules;
using Cronotune.Tools.Deezer;
using Cronotune.Tools.Spotify;

namespace Cronotune.Tools.Matching;

// spec.md §8.2: title similarity × artist similarity × duration proximity, accepted at >= 0.85 within ±3 s.
public static class DeezerMatchScorer
{
    public const double AcceptThreshold = 0.85;
    public const double MaxDurationDifferenceSeconds = 3;

    // Duration proximity falls linearly from 1 to 0 at this many seconds apart.
    private const double DurationFalloffSeconds = 30;

    // TextNormaliser strips "(Live At Wembley …)", and a live take can run within 3 s of the studio cut, so a version
    // the Spotify title doesn't name costs enough to fall below the threshold on its own.
    private const double UnrequestedVersionPenalty = 0.8;
    private static readonly HashSet<string> VersionMarkers =
        ["live", "remix", "acoustic", "instrumental", "karaoke", "demo", "unplugged", "cover"];

    public static MatchScore Score(ScrapedTrack track, DeezerCandidate candidate)
    {
        var title = JaroWinkler.Similarity(TextNormaliser.Normalise(track.Title), TextNormaliser.Normalise(candidate.Title));
        var artist = JaroWinkler.Similarity(TextNormaliser.Normalise(track.Artist), TextNormaliser.Normalise(candidate.Artist));
        var durationDifference = Math.Abs(track.DurationMs / 1000.0 - candidate.DurationSeconds);
        var duration = Math.Max(0, 1 - durationDifference / DurationFalloffSeconds);
        var version = NamesAnUnrequestedVersion(track.Title, candidate.Title) ? UnrequestedVersionPenalty : 1;

        var score = title * artist * duration * version;
        return new MatchScore(candidate, score, score >= AcceptThreshold && durationDifference <= MaxDurationDifferenceSeconds);
    }

    private static bool NamesAnUnrequestedVersion(string spotifyTitle, string deezerTitle)
    {
        var requested = Words(spotifyTitle);
        return Words(deezerTitle).Any(word => VersionMarkers.Contains(word) && !requested.Contains(word));
    }

    private static HashSet<string> Words(string title) => [.. TextNormaliser.NormaliseKeepingSuffixes(title).Split(' ')];
}

public sealed record MatchScore(DeezerCandidate Candidate, double Score, bool IsAccepted);
