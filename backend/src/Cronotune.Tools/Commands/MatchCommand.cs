using System.CommandLine;
using Cronotune.Domain.Rules;
using Cronotune.Tools.Csv;
using Cronotune.Tools.Deezer;
using Cronotune.Tools.Matching;
using Cronotune.Tools.Spotify;

namespace Cronotune.Tools.Commands;

// match <playlist-id>.csv --out matched.csv: finds each scraped track's Deezer id (spec.md §8.2).
public static class MatchCommand
{
    public static Command Create(DeezerClient deezer)
    {
        var scrapedFile = new Argument<FileInfo>("scraped-csv") { Description = "A <playlist-id>.csv written by scrape" };
        var outFile = new Option<FileInfo>("--out")
        {
            Description = "Where to write matched.csv, keeping accepted matches and source dates on a rerun",
            Required = true,
        };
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
                var file = parseResult.GetRequiredValue(outFile);
                var previous = file is { Exists: true, Length: > 0 }
                    ? await MatchedTracksCsv.ReadAsync(file.FullName, cancellationToken)
                    : [];
                // Playlists may repeat a track. Pair occurrences in order without collapsing their reviews.
                var byId = previous.GroupBy(row => row.SpotifyId).ToDictionary(group => group.Key, group => new Queue<MatchedTrack>(group));

                var matched = new List<MatchedTrack>(tracks.Count);
                foreach (var track in tracks)
                {
                    var saved = byId.TryGetValue(track.Id, out var rows) && rows.TryDequeue(out var row) ? row : null;
                    matched.Add(await MatchAsync(track, saved, deezer, cancellationToken));

                    if (matched.Count % 50 == 0)
                    {
                        await output.WriteLineAsync($"{matched.Count}/{tracks.Count} tracks processed");
                    }
                }

                await MatchedTracksCsv.WriteAsync(file.FullName, matched, cancellationToken);

                var accepted = matched.Count(track => track.Accepted);
                var notFound = matched.Count(track => track.DeezerId is null);
                await output.WriteLineAsync(
                    $"{accepted} accepted, {matched.Count - accepted - notFound} to review, {notFound} not found: {file.FullName}");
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

    private static async Task<MatchedTrack> MatchAsync(
        ScrapedTrack track, MatchedTrack? previous, DeezerClient deezer, CancellationToken cancellationToken)
    {
        // An approval belongs to the chosen recording, not to whatever a new search happens to return.
        if (previous is { Accepted: true, DeezerId: not null })
        {
            return previous with
            {
                Title = track.Title,
                Artist = track.Artist,
                ReleaseDate = track.ReleaseDate,
                DurationMs = track.DurationMs,
            };
        }

        var query = $"{TextNormaliser.Normalise(track.Artist)} {TextNormaliser.Normalise(track.Title)}".Trim();
        var candidates = query.Length == 0 ? [] : await deezer.SearchAsync(query, cancellationToken);
        var best = candidates
            .Select(candidate => DeezerMatchScorer.Score(track, candidate))
            .OrderByDescending(match => match.Score)
            .ThenByDescending(match => match.Candidate.Rank) // the more played release, usually the original
            .FirstOrDefault();
        var releaseDate = best is null ? null : await deezer.GetReleaseDateAsync(best.Candidate.Id, cancellationToken);

        return new MatchedTrack(
            track.Id, track.Title, track.Artist, track.ReleaseDate, track.DurationMs,
            best?.Candidate.Id, best?.Candidate.Title, best?.Candidate.Artist, best?.Candidate.DurationSeconds * 1000,
            releaseDate, Math.Round(best?.Score ?? 0, 3), best?.IsAccepted ?? false)
        {
            MusicBrainzReleaseDate = previous?.MusicBrainzReleaseDate,
            WikidataReleaseDate = previous?.WikidataReleaseDate,
        };
    }
}
