using System.CommandLine;
using Cronotune.Domain.Rules;
using Cronotune.Tools.Csv;
using Cronotune.Tools.Deezer;
using Cronotune.Tools.Matching;

namespace Cronotune.Tools.Commands;

// match <playlist-id>.csv --out matched.csv: finds each scraped track's Deezer id (spec.md §8.2).
public static class MatchCommand
{
    public static Command Create(DeezerClient deezer)
    {
        var scrapedFile = new Argument<FileInfo>("scraped-csv") { Description = "A <playlist-id>.csv written by scrape" };
        var outFile = new Option<FileInfo>("--out") { Description = "Where to write matched.csv", Required = true };
        var command = new Command("match", "Match each scraped track to a Deezer track, flagging weak matches for review")
        {
            scrapedFile,
            outFile,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var output = parseResult.InvocationConfiguration.Output;
            try
            {
                var tracks = await ScrapedTracksCsv.ReadAsync(parseResult.GetRequiredValue(scrapedFile).FullName, cancellationToken);
                var matched = new List<MatchedTrack>(tracks.Count);
                foreach (var track in tracks)
                {
                    var query = $"{TextNormaliser.Normalise(track.Artist)} {TextNormaliser.Normalise(track.Title)}".Trim();
                    var candidates = query.Length == 0 ? [] : await deezer.SearchAsync(query, cancellationToken);
                    var best = candidates
                        .Select(candidate => DeezerMatchScorer.Score(track, candidate))
                        .OrderByDescending(match => match.Score)
                        .ThenByDescending(match => match.Candidate.Rank) // the more played release, usually the original
                        .FirstOrDefault();
                    var releaseDate = best is null ? null : await deezer.GetReleaseDateAsync(best.Candidate.Id, cancellationToken);

                    matched.Add(new MatchedTrack(
                        track.Id, track.Title, track.Artist, track.ReleaseDate, track.DurationMs,
                        best?.Candidate.Id, best?.Candidate.Title, best?.Candidate.Artist, best?.Candidate.DurationSeconds * 1000,
                        releaseDate, Math.Round(best?.Score ?? 0, 3), best?.IsAccepted ?? false));

                    if (matched.Count % 50 == 0)
                    {
                        await output.WriteLineAsync($"{matched.Count}/{tracks.Count} tracks searched");
                    }
                }

                var outPath = parseResult.GetRequiredValue(outFile).FullName;
                await MatchedTracksCsv.WriteAsync(outPath, matched, cancellationToken);

                var accepted = matched.Count(track => track.Accepted);
                var notFound = matched.Count(track => track.DeezerId is null);
                await output.WriteLineAsync(
                    $"{accepted} accepted, {matched.Count - accepted - notFound} to review, {notFound} not found: {outPath}");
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
}
