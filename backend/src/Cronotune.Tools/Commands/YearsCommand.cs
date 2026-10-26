using System.CommandLine;
using Cronotune.Tools.Csv;
using Cronotune.Tools.MusicBrainz;
using Cronotune.Tools.Wikidata;

namespace Cronotune.Tools.Commands;

// years matched.csv... [--refresh]: fills each row's musicbrainz_release_date (the recording's first release) and
// wikidata_release_date (the song's publication), in place (docs/adr/0008). Dates already there are kept unless
// --refresh, so running it again only retries the rest: those a source found nothing for, and those it kept refusing,
// which are skipped rather than stopping the run. The two sources are asked at the same time.
public static class YearsCommand
{
    private const int SaveEvery = 50;

    public static Command Create(MusicBrainzClient musicBrainz, WikidataClient wikidata)
    {
        var matchedFiles = new Argument<FileInfo[]>("matched-csv") { Description = "matched.csv files written by match", Arity = ArgumentArity.OneOrMore };
        var refresh = new Option<bool>("--refresh") { Description = "Look up every row again, not just those missing a date" };
        var command = new Command("years", "Look up each matched track's original release date on MusicBrainz and Wikidata")
        {
            matchedFiles,
            refresh,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var output = parseResult.InvocationConfiguration.Output;
            var lookUpAll = parseResult.GetValue(refresh);
            // A track on two decks is looked up once: both files get the same answer.
            var lookedUp = new Dictionary<string, MatchedTrack>();
            try
            {
                foreach (var file in parseResult.GetRequiredValue(matchedFiles))
                {
                    var rows = await MatchedTracksCsv.ReadAsync(file.FullName, cancellationToken);
                    var refused = 0;
                    for (var i = 0; i < rows.Count; i++)
                    {
                        var row = rows[i];
                        if (lookedUp.TryGetValue(row.SpotifyId, out var known))
                        {
                            rows[i] = row with { MusicBrainzReleaseDate = known.MusicBrainzReleaseDate, WikidataReleaseDate = known.WikidataReleaseDate };
                        }
                        else
                        {
                            var musicBrainzDate = lookUpAll || row.MusicBrainzReleaseDate is null
                                ? AskAsync(() => musicBrainz.FindFirstReleaseDateAsync(row.Artist, row.Title, row.DurationMs, cancellationToken))
                                : Task.FromResult<Answer>(new(row.MusicBrainzReleaseDate, Refused: false));
                            var wikidataDate = lookUpAll || row.WikidataReleaseDate is null
                                ? AskAsync(() => wikidata.FindPublicationDateAsync(row.Artist, row.Title, cancellationToken))
                                : Task.FromResult<Answer>(new(row.WikidataReleaseDate, Refused: false));
                            var (fromMusicBrainz, fromWikidata) = (await musicBrainzDate, await wikidataDate);
                            refused += (fromMusicBrainz.Refused ? 1 : 0) + (fromWikidata.Refused ? 1 : 0);
                            // A refused refresh keeps the date it had.
                            rows[i] = lookedUp[row.SpotifyId] = row with
                            {
                                MusicBrainzReleaseDate = fromMusicBrainz.Refused ? row.MusicBrainzReleaseDate : fromMusicBrainz.Date,
                                WikidataReleaseDate = fromWikidata.Refused ? row.WikidataReleaseDate : fromWikidata.Date,
                            };
                        }

                        if ((i + 1) % SaveEvery == 0)
                        {
                            await MatchedTracksCsv.WriteAsync(file.FullName, rows, cancellationToken);
                            await output.WriteLineAsync($"{file.Name}: {i + 1}/{rows.Count} looked up");
                        }
                    }

                    await MatchedTracksCsv.WriteAsync(file.FullName, rows, cancellationToken);
                    await output.WriteLineAsync(
                        $"{file.Name}: of {rows.Count}, {rows.Count(row => row.MusicBrainzReleaseDate is not null)} have a MusicBrainz date "
                        + $"and {rows.Count(row => row.WikidataReleaseDate is not null)} a Wikidata date"
                        + (refused > 0 ? $"; {refused} lookups were refused, run years again to retry them" : ""));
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

    private static async Task<Answer> AskAsync(Func<Task<string?>> lookup)
    {
        try
        {
            return new Answer(await lookup(), Refused: false);
        }
        catch (SourceUnavailableException)
        {
            return new Answer(null, Refused: true);
        }
    }

    private sealed record Answer(string? Date, bool Refused);
}
