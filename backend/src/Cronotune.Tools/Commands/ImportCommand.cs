using System.CommandLine;
using Cronotune.Tools.Csv;

namespace Cronotune.Tools.Commands;

// import <exportify.csv> --out <playlist-id>.csv: stands in for scrape when Spotify refuses the seeder's app.
public static class ImportCommand
{
    public static Command Create()
    {
        var exportFile = new Argument<FileInfo>("exportify-csv") { Description = "A playlist exported by exportify.net" };
        var outFile = new Option<FileInfo>("--out") { Description = "Where to write the scraped tracks CSV", Required = true };
        var command = new Command("import", "Convert an Exportify playlist export into the CSV scrape writes, for match")
        {
            exportFile,
            outFile,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            try
            {
                var playlist = await ExportifyCsv.ReadAsync(parseResult.GetRequiredValue(exportFile).FullName, cancellationToken);
                var outPath = parseResult.GetRequiredValue(outFile).FullName;
                await ScrapedTracksCsv.WriteAsync(outPath, playlist.Tracks, cancellationToken);
                await parseResult.InvocationConfiguration.Output.WriteLineAsync(
                    $"{playlist.Tracks.Count} tracks ({playlist.Skipped} skipped): {outPath}");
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
