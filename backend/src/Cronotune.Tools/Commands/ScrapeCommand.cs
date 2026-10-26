using System.CommandLine;
using Cronotune.Tools.Csv;
using Cronotune.Tools.Spotify;

namespace Cronotune.Tools.Commands;

// scrape <playlists-file>: one sign-in, then <playlist-id>.csv per playlist, next to the file (spec.md §8.1).
public static class ScrapeCommand
{
    public static Command Create(SpotifyAuthorizer authorizer, SpotifyPlaylistReader reader)
    {
        var playlistsFile = new Argument<FileInfo>("playlists-file")
        {
            Description = "A text file with one Spotify playlist link per line; blank lines and # comments are ignored",
        };
        var command = new Command("scrape", "Write each playlist's tracks to <playlist-id>.csv next to the playlists file")
        {
            playlistsFile,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var file = parseResult.GetRequiredValue(playlistsFile);
            var output = parseResult.InvocationConfiguration.Output;
            try
            {
                var playlistIds = await ReadPlaylistIdsAsync(file, cancellationToken);
                var accessToken = await authorizer.GetAccessTokenAsync(cancellationToken);
                foreach (var playlistId in playlistIds)
                {
                    var playlist = await reader.ReadAsync(playlistId, accessToken, cancellationToken);
                    var csvPath = Path.Combine(file.DirectoryName!, $"{playlistId}.csv");
                    await ScrapedTracksCsv.WriteAsync(csvPath, playlist.Tracks, cancellationToken);
                    await output.WriteLineAsync(
                        $"{Path.GetFileName(csvPath)}: {playlist.Tracks.Count} tracks"
                        + (playlist.Skipped > 0 ? $" ({playlist.Skipped} skipped: local files, episodes or unavailable)" : ""));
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

    private static async Task<List<string>> ReadPlaylistIdsAsync(FileInfo file, CancellationToken cancellationToken)
    {
        if (!file.Exists)
        {
            throw new SeederException($"{file.FullName} does not exist.");
        }

        var lines = await File.ReadAllLinesAsync(file.FullName, cancellationToken);
        var ids = new List<string>();
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            ids.Add(PlaylistLinks.TryParseId(line)
                ?? throw new SeederException($"{file.Name} line {index + 1} is not a Spotify playlist link: {line}"));
        }

        return ids.Count > 0 ? ids : throw new SeederException($"{file.Name} lists no playlists.");
    }
}
