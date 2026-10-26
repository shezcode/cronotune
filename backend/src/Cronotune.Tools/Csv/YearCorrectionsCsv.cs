using System.Globalization;
using CsvHelper;

namespace Cronotune.Tools.Csv;

// year-corrections.csv: spotify_id,year,note. A reviewer's original release years (spec.md §8.3), read by seed as
// Manual years. Kept in the repo so a fresh database gets them too; one file serves every deck.
public static class YearCorrectionsCsv
{
    private static readonly string[] Columns = ["spotify_id", "year", "note"];

    public static async Task<Dictionary<string, int>> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new SeederException($"{path} does not exist.");
        }

        using var reader = new StreamReader(path);
        using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
        if (!await csv.ReadAsync() || !csv.ReadHeader() || !Columns.SequenceEqual(csv.HeaderRecord!))
        {
            throw new SeederException($"{path} must start with the header {string.Join(",", Columns)}.");
        }

        var years = new Dictionary<string, int>();
        while (await csv.ReadAsync())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = csv.Parser.RawRow;
            var spotifyId = csv.GetField("spotify_id")?.Trim();
            if (csv.Parser.Count != Columns.Length
                || string.IsNullOrEmpty(spotifyId)
                || !int.TryParse(csv.GetField("year"), NumberStyles.None, CultureInfo.InvariantCulture, out var year)
                || year is < 1000 or > 9999)
            {
                throw new SeederException($"{path} line {line}: needs exactly spotify_id,year,note with a four-digit year (quote a note that has commas).");
            }

            if (!years.TryAdd(spotifyId, year))
            {
                throw new SeederException($"{path} line {line}: {spotifyId} is already corrected on an earlier line.");
            }
        }

        return years;
    }
}
