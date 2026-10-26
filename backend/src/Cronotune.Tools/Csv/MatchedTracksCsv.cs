using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using Cronotune.Domain.Rules;

namespace Cronotune.Tools.Csv;

// matched.csv: written by match, read by seed (step 3.4). One row per scraped track, carrying the best Deezer
// candidate if there was any. Only rows with accepted = true are playable; a reviewer may check a candidate and
// set accepted to true by hand.
public static class MatchedTracksCsv
{
    private const string MusicBrainzColumn = "musicbrainz_release_date";
    private const string WikidataColumn = "wikidata_release_date";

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
            var rows = new List<MatchedTrack>();
            await csv.ReadAsync();
            csv.ReadHeader();
            while (await csv.ReadAsync())
            {
                cancellationToken.ThrowIfCancellationRequested();
                // The constructor-built record skips property maps, so the optional columns are read by hand.
                rows.Add(csv.GetRecord<MatchedTrack>() with
                {
                    MusicBrainzReleaseDate = OptionalField(csv, MusicBrainzColumn),
                    WikidataReleaseDate = OptionalField(csv, WikidataColumn),
                });
            }

            return rows;
        }
        catch (CsvHelperException failure)
        {
            throw new SeederException($"{path} is not a matched tracks CSV: {failure.InnerException?.Message ?? failure.Message}");
        }
    }

    private static string? OptionalField(CsvReader csv, string column) =>
        csv.TryGetField<string>(column, out var value) && !string.IsNullOrEmpty(value) ? value : null;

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

            // Written by years, after match; a file from before that step has no such columns.
            Map(track => track.MusicBrainzReleaseDate).Name(MusicBrainzColumn).Optional();
            Map(track => track.WikidataReleaseDate).Name(WikidataColumn).Optional();

            // Lowercase, as a reviewer types it when accepting a candidate by hand. Reading accepts either case.
            Map(track => track.Accepted).Convert(args => args.Value.Accepted ? "true" : "false");
        }
    }
}

// Title, Artist and ReleaseDate are Spotify's; MatchConfidence is the best candidate's score (0 when none).
// MusicBrainzReleaseDate (the recording's first release) and WikidataReleaseDate (the song's publication) are filled
// in by years (docs/adr/0008).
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
    bool Accepted)
{
    public string? MusicBrainzReleaseDate { get; init; }

    public string? WikidataReleaseDate { get; init; }

    // The year this row gets (YearCorrectionPolicy), shared by seed and evaluate. A rejected candidate's date is some
    // other recording's, so it gets no vote.
    public YearDecision? DecideYear(int? manualYear) => YearCorrectionPolicy.Decide(
        deezerYear: Accepted ? YearOf(DeezerReleaseDate) : null,
        spotifyYear: YearOf(ReleaseDate),
        musicBrainzYear: YearOf(MusicBrainzReleaseDate),
        wikidataYear: YearOf(WikidataReleaseDate),
        manualYear: manualYear);

    // Dates are "1975", "1975-10" or "1975-10-31"; anything else, or an empty cell, is no vote.
    public static int? YearOf(string? date) =>
        date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), out var year) && year > 0 ? year : null;
}
