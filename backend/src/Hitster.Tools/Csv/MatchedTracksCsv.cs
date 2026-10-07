using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;

namespace Hitster.Tools.Csv;

// matched.csv: written by match, read by seed (step 3.4). One row per scraped track, carrying the best Deezer
// candidate if there was any. Only rows with accepted = true are playable; a reviewer may check a candidate and
// set accepted to true by hand.
public static class MatchedTracksCsv
{
    public static async Task WriteAsync(string path, IEnumerable<MatchedTrack> tracks, CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(path);
        await using var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);
        csv.Context.RegisterClassMap<MatchedTrackMap>();
        await csv.WriteRecordsAsync(tracks, cancellationToken);
    }

    private sealed class MatchedTrackMap : ClassMap<MatchedTrack>
    {
        public MatchedTrackMap()
        {
            Map(track => track.SpotifyId).Name("spotify_id");
            Map(track => track.Title).Name("title");
            Map(track => track.Artist).Name("artist");
            Map(track => track.ReleaseDate).Name("release_date");
            Map(track => track.DurationMs).Name("duration_ms");
            Map(track => track.DeezerId).Name("deezer_id");
            Map(track => track.DeezerTitle).Name("deezer_title");
            Map(track => track.DeezerArtist).Name("deezer_artist");
            Map(track => track.DeezerDurationMs).Name("deezer_duration_ms");
            Map(track => track.DeezerReleaseDate).Name("deezer_release_date");
            Map(track => track.MatchConfidence).Name("match_confidence");
            Map(track => track.Accepted).Name("accepted").Convert(args => args.Value.Accepted ? "true" : "false");
        }
    }
}

// Title, Artist and ReleaseDate are Spotify's; MatchConfidence is the best candidate's score (0 when none).
public sealed record MatchedTrack(
    string SpotifyId,
    string Title,
    string Artist,
    string? ReleaseDate,
    int DurationMs,
    long? DeezerId,
    string? DeezerTitle,
    string? DeezerArtist,
    int? DeezerDurationMs,
    string? DeezerReleaseDate,
    double MatchConfidence,
    bool Accepted);
