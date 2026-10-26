using System.CommandLine;
using System.Globalization;
using CsvHelper;
using Cronotune.Domain.Entities;
using Cronotune.Domain.Rules;
using Cronotune.Tools.Csv;

namespace Cronotune.Tools.Commands;

// evaluate matched.csv... --corrections year-corrections.csv [--review-out year-review.csv]: scores the year vote
// (docs/adr/0008) against the years a person reviewed, says whether each deck would activate, and lists the flagged
// playable tracks still to review. Needs no database: it reads the same files seed does.
public static class EvaluateCommand
{
    public static Command Create()
    {
        var matchedFiles = new Argument<FileInfo[]>("matched-csv") { Description = "matched.csv files with years looked up", Arity = ArgumentArity.OneOrMore };
        var correctionsFile = new Option<FileInfo>("--corrections") { Description = "The year-corrections.csv of reviewed years", Required = true };
        var reviewFile = new Option<FileInfo>("--review-out") { Description = "Write the flagged playable tracks, uncorrected, to this file" };
        var command = new Command("evaluate", "Score the automatic years against the reviewed ones and list what is left to review")
        {
            matchedFiles,
            correctionsFile,
            reviewFile,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var output = parseResult.InvocationConfiguration.Output;
            try
            {
                var corrections = await YearCorrectionsCsv.ReadAsync(parseResult.GetRequiredValue(correctionsFile).FullName, cancellationToken);
                var decks = new List<(string Name, List<MatchedTrack> Rows)>();
                foreach (var file in parseResult.GetRequiredValue(matchedFiles))
                {
                    decks.Add((DeckName(file), await MatchedTracksCsv.ReadAsync(file.FullName, cancellationToken)));
                }

                var tracks = decks.SelectMany(deck => deck.Rows).DistinctBy(row => row.SpotifyId).ToList();
                await ScoreAsync(output, tracks, corrections);

                foreach (var (name, rows) in decks)
                {
                    var playable = rows.Where(row => row.Accepted).ToList();
                    var verified = playable.Count(row => row.DecideYear(Correction(corrections, row))?.Verified == true);
                    await output.WriteLineAsync($"{name}: {verified} of {playable.Count} playable tracks year-verified, counting corrections: "
                        + (Deck.MeetsActivationThreshold(verified, playable.Count) ? "would be active." : "would be inactive."));
                }

                if (parseResult.GetValue(reviewFile) is { } review)
                {
                    var count = await WriteReviewAsync(review.FullName, decks, corrections, cancellationToken);
                    await output.WriteLineAsync($"Wrote {count} tracks to review to {review.Name}.");
                }

                return 0;
            }
            catch (SeederException failure)
            {
                await parseResult.InvocationConfiguration.Error.WriteLineAsync(failure.Message);
                return 1;
            }
        });
        return command;
    }

    // What the vote alone would have stored for each reviewed track. A verified year that is wrong reaches games, so
    // those are listed one by one; a wrong flagged year only costs a reviewer a correction.
    private static async Task ScoreAsync(TextWriter output, List<MatchedTrack> tracks, Dictionary<string, int> corrections)
    {
        var reviewed = tracks
            .Where(row => corrections.ContainsKey(row.SpotifyId))
            .Select(row => (Row: row, Truth: corrections[row.SpotifyId], Decision: row.DecideYear(manualYear: null)))
            .Where(scored => scored.Decision is not null)
            .ToList();
        if (reviewed.Count == 0)
        {
            await output.WriteLineAsync("No reviewed years among these tracks to score against.");
            return;
        }

        var verified = reviewed.Where(scored => scored.Decision!.Verified).ToList();
        var flagged = reviewed.Where(scored => !scored.Decision!.Verified).ToList();
        await output.WriteLineAsync($"Against {reviewed.Count} reviewed years:");
        await output.WriteLineAsync($"  verified {verified.Count}: {Accuracy(verified)}");
        await output.WriteLineAsync($"  flagged {flagged.Count}, best guess {Accuracy(flagged)}");
        foreach (var (row, truth, decision) in verified.Where(scored => scored.Decision!.Year != scored.Truth))
        {
            await output.WriteLineAsync($"  verified {decision!.Year}, reviewed {truth}: {row.Artist} - {row.Title} ({Sources(row)})");
        }
    }

    private static string Accuracy(List<(MatchedTrack Row, int Truth, YearDecision? Decision)> scored) =>
        $"{scored.Count(item => item.Decision!.Year == item.Truth)} exact, "
        + $"{scored.Count(item => Math.Abs(item.Decision!.Year - item.Truth) == 1)} a year off, "
        + $"{scored.Count(item => Math.Abs(item.Decision!.Year - item.Truth) > 1)} wrong";

    // spotify_id,year,note, the corrections file's format: a reviewer fixes the year and moves the line across.
    private static async Task<int> WriteReviewAsync(
        string path, List<(string Name, List<MatchedTrack> Rows)> decks, Dictionary<string, int> corrections, CancellationToken cancellationToken)
    {
        var flagged = decks
            .SelectMany(deck => deck.Rows.Where(row => row.Accepted).Select(row => (deck.Name, Row: row)))
            .Where(entry => !corrections.ContainsKey(entry.Row.SpotifyId))
            .GroupBy(entry => entry.Row.SpotifyId)
            .Select(group => (Row: group.First().Row, Decks: string.Join(" + ", group.Select(entry => entry.Name)), Decision: group.First().Row.DecideYear(manualYear: null)))
            .Where(entry => entry.Decision is { Verified: false })
            .OrderBy(entry => entry.Row.Artist, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Row.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        await using var writer = new StreamWriter(path);
        await using var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);
        foreach (var header in new[] { "spotify_id", "year", "note" })
        {
            csv.WriteField(header);
        }

        await csv.NextRecordAsync();
        foreach (var (row, deckNames, decision) in flagged)
        {
            csv.WriteField(row.SpotifyId);
            csv.WriteField(decision!.Year);
            csv.WriteField($"check: {row.Artist} - {row.Title} [{deckNames}] {Sources(row)}");
            await csv.NextRecordAsync();
        }

        return flagged.Count;
    }

    private static string Sources(MatchedTrack row) =>
        $"MusicBrainz {Year(row.MusicBrainzReleaseDate)}, Wikidata {Year(row.WikidataReleaseDate)}, "
        + $"Spotify {Year(row.ReleaseDate)}, Deezer {Year(row.Accepted ? row.DeezerReleaseDate : null)}";

    private static string Year(string? date) => MatchedTrack.YearOf(date)?.ToString(CultureInfo.InvariantCulture) ?? "-";

    private static int? Correction(Dictionary<string, int> corrections, MatchedTrack row) =>
        corrections.TryGetValue(row.SpotifyId, out var year) ? year : null;

    // "Cronotune-Esp.matched.csv" -> "Cronotune-Esp"
    private static string DeckName(FileInfo file) => file.Name.Replace(".matched.csv", "", StringComparison.OrdinalIgnoreCase);
}
