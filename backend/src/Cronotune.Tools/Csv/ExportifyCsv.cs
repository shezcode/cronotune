using System.Globalization;
using CsvHelper;
using Cronotune.Tools.Spotify;

namespace Cronotune.Tools.Csv;

// A playlist exported by Exportify (exportify.net), read as the tracks scrape would have written. The workaround for
// when Spotify refuses the seeder's own app, e.g. because its owner lacks Premium. Only the columns scrape keeps are read.
public static class ExportifyCsv
{
    private const string TrackUriPrefix = "spotify:track:";
    private static readonly string[] Columns = ["Track URI", "Track Name", "Artist Name(s)", "Release Date", "Duration (ms)"];

    public static async Task<PlaylistTracks> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new SeederException($"{path} does not exist.");
        }

        using var reader = new StreamReader(path); // detects and drops Exportify's byte order mark
        using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
        if (!await csv.ReadAsync() || !csv.ReadHeader())
        {
            throw new SeederException($"{path} is empty.");
        }

        var missing = Columns.Where(column => !csv.HeaderRecord!.Contains(column)).ToList();
        if (missing.Count > 0)
        {
            throw new SeederException($"{path} is not an Exportify export: it has no {string.Join(", ", missing)} column.");
        }

        var tracks = new List<ScrapedTrack>();
        var skipped = 0;
        while (await csv.ReadAsync())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var uri = csv.GetField("Track URI")!;
            var artist = csv.GetField("Artist Name(s)")!.Split(';')[0].Trim(); // primary artist only (spec.md §4.1)
            if (!uri.StartsWith(TrackUriPrefix, StringComparison.Ordinal)
                || artist.Length == 0
                || !int.TryParse(csv.GetField("Duration (ms)"), CultureInfo.InvariantCulture, out var durationMs))
            {
                skipped++; // local files and episodes, as scrape skips them
                continue;
            }

            var releaseDate = csv.GetField("Release Date");
            tracks.Add(new ScrapedTrack(
                uri[TrackUriPrefix.Length..], csv.GetField("Track Name")!, artist,
                string.IsNullOrWhiteSpace(releaseDate) ? null : releaseDate, durationMs));
        }

        return new PlaylistTracks(tracks, skipped);
    }
}
