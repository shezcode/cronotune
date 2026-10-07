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

    public static async Task<List<MatchedTrack>> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new SeederException($"{path} does not exist.");
        }

        using var reader = new StreamReader(path);
        using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
        csv.Context.RegisterClassMap<MatchedTrackMap>();
        try
        {
            return await csv.GetRecordsAsync<MatchedTrack>(cancellationToken).ToListAsync(cancellationToken);
        }
        catch (CsvHelperException failure)
        {
            throw new SeederException($"{path} is not a matched tracks CSV: {failure.InnerException?.Message ?? failure.Message}");
        }
    }

    // Maps the properties for writing and the record's constructor parameters for reading, to the same columns.
    private sealed class MatchedTrackMap : ClassMap<MatchedTrack>
    {
        private static readonly (string Member, string Column)[] Columns =
        [
            (nameof(MatchedTrack.SpotifyId), "spotify_id"),
            (nameof(MatchedTrack.Title), "title"),
            (nameof(MatchedTrack.Artist), "artist"),
            (nameof(MatchedTrack.ReleaseDate), "release_date"),
            (nameof(MatchedTrack.DurationMs), "duration_ms"),
            (nameof(MatchedTrack.DeezerId), "deezer_id"),
            (nameof(MatchedTrack.DeezerTitle), "deezer_title"),
            (nameof(MatchedTrack.DeezerArtist), "deezer_artist"),
            (nameof(MatchedTrack.DeezerDurationMs), "deezer_duration_ms"),
            (nameof(MatchedTrack.DeezerReleaseDate), "deezer_release_date"),
            (nameof(MatchedTrack.MatchConfidence), "match_confidence"),
            (nameof(MatchedTrack.Accepted), "accepted"),
        ];

        public MatchedTrackMap()
        {
            foreach (var (member, column) in Columns)
            {
                Map(typeof(MatchedTrack), typeof(MatchedTrack).GetProperty(member)!).Name(column);
                Parameter(member).Name(column);
            }

            // Lowercase, as a reviewer types it when accepting a candidate by hand. Reading accepts either case.
            Map(track => track.Accepted).Convert(args => args.Value.Accepted ? "true" : "false");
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
