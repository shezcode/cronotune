using System.CommandLine;
using Hitster.Tools.Csv;
using Hitster.Tools.MusicBrainz;

namespace Hitster.Tools.Commands;

// years matched.csv...: fills each row's musicbrainz_release_date, the recording's first release (docs/adr/0006), in
// place. Rows that already have one are kept, so running it again only retries the rest: those MusicBrainz found no
// date for, and those it kept refusing, which are skipped rather than stopping the run.
public static class YearsCommand
{
    private const int SaveEvery = 50;

    public static Command Create(MusicBrainzClient musicBrainz)
    {
        var matchedFiles = new Argument<FileInfo[]>("matched-csv") { Description = "matched.csv files written by match", Arity = ArgumentArity.OneOrMore };
        var command = new Command("years", "Look up each matched track's original release date on MusicBrainz")
        {
            matchedFiles,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var output = parseResult.InvocationConfiguration.Output;
            try
            {
                foreach (var file in parseResult.GetRequiredValue(matchedFiles))
                {
                    var rows = await MatchedTracksCsv.ReadAsync(file.FullName, cancellationToken);
                    var found = 0;
                    var refused = 0;
                    for (var i = 0; i < rows.Count; i++)
                    {
                        if (rows[i].MusicBrainzReleaseDate is null)
                        {
                            try
                            {
                                var date = await musicBrainz.FindFirstReleaseDateAsync(rows[i].Artist, rows[i].Title, cancellationToken);
                                rows[i] = rows[i] with { MusicBrainzReleaseDate = date };
                            }
                            catch (MusicBrainzUnavailableException)
                            {
                                refused++;
                            }
                        }

                        found += rows[i].MusicBrainzReleaseDate is null ? 0 : 1;
                        if ((i + 1) % SaveEvery == 0)
                        {
                            await MatchedTracksCsv.WriteAsync(file.FullName, rows, cancellationToken);
                            await output.WriteLineAsync($"{file.Name}: {i + 1}/{rows.Count} looked up");
                        }
                    }

                    await MatchedTracksCsv.WriteAsync(file.FullName, rows, cancellationToken);
                    await output.WriteLineAsync($"{file.Name}: {found} of {rows.Count} have a MusicBrainz date"
                        + (refused > 0 ? $"; MusicBrainz kept refusing {refused}, run years again to retry them" : ""));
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
}
