using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using Cronotune.Tools.Spotify;

namespace Cronotune.Tools.Csv;

// <playlist-id>.csv: written by scrape, read by match. Columns per spec.md §8.1.
public static class ScrapedTracksCsv
{
    public static async Task WriteAsync(string path, IEnumerable<ScrapedTrack> tracks, CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(path);
        await using var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);
        csv.Context.RegisterClassMap<ScrapedTrackMap>();
        await csv.WriteRecordsAsync(tracks, cancellationToken);
    }

    public static async Task<List<ScrapedTrack>> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new SeederException($"{path} does not exist.");
        }

        using var reader = new StreamReader(path);
        using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
        csv.Context.RegisterClassMap<ScrapedTrackMap>();
        try
        {
            return await csv.GetRecordsAsync<ScrapedTrack>(cancellationToken).ToListAsync(cancellationToken);
        }
        catch (CsvHelperException failure)
        {
            throw new SeederException($"{path} is not a scraped tracks CSV: {failure.InnerException?.Message ?? failure.Message}");
        }
    }

    // Maps the properties for writing and the record's constructor parameters for reading, to the same columns.
    private sealed class ScrapedTrackMap : ClassMap<ScrapedTrack>
    {
        private static readonly (string Member, string Column)[] Columns =
        [
            (nameof(ScrapedTrack.Id), "id"),
            (nameof(ScrapedTrack.Title), "title"),
            (nameof(ScrapedTrack.Artist), "artist"),
            (nameof(ScrapedTrack.ReleaseDate), "release_date"),
            (nameof(ScrapedTrack.DurationMs), "duration_ms"),
        ];

        public ScrapedTrackMap()
        {
            foreach (var (member, column) in Columns)
            {
                Map(typeof(ScrapedTrack), typeof(ScrapedTrack).GetProperty(member)!).Name(column);
                Parameter(member).Name(column);
            }
        }
    }
}
