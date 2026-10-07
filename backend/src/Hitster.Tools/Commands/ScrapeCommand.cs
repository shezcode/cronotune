using System.CommandLine;
using System.Globalization;
using System.Text.RegularExpressions;
using CsvHelper;
using CsvHelper.Configuration;
using Hitster.Tools.Spotify;

namespace Hitster.Tools.Commands;

// scrape <playlists-file>: one sign-in, then <playlist-id>.csv per playlist, next to the file (spec.md §8.1).
public static partial class ScrapeCommand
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
                    await WriteCsvAsync(csvPath, playlist.Tracks, cancellationToken);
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

            var match = PlaylistLink().Match(line);
            ids.Add(match.Success
                ? match.Groups["id"].Value
                : throw new SeederException($"{file.Name} line {index + 1} is not a Spotify playlist link: {line}"));
        }

        return ids.Count > 0 ? ids : throw new SeederException($"{file.Name} lists no playlists.");
    }

    private static async Task WriteCsvAsync(string path, IEnumerable<ScrapedTrack> tracks, CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(path);
        await using var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);
        csv.Context.RegisterClassMap<ScrapedTrackMap>();
        await csv.WriteRecordsAsync(tracks, cancellationToken);
    }

    // https://open.spotify.com/playlist/<id>?si=…, the same with a locale segment (/intl-es/), spotify:playlist:<id>, or a bare id.
    [GeneratedRegex(@"^(?:https://open\.spotify\.com/(?:intl-[a-z-]+/)?playlist/|spotify:playlist:)?(?<id>[A-Za-z0-9]+)(?:\?.*)?$")]
    private static partial Regex PlaylistLink();

    // The column names spec.md §8.1 documents, which the match command (step 3.2) reads.
    private sealed class ScrapedTrackMap : ClassMap<ScrapedTrack>
    {
        public ScrapedTrackMap()
        {
            Map(track => track.Id).Name("id");
            Map(track => track.Title).Name("title");
            Map(track => track.Artist).Name("artist");
            Map(track => track.ReleaseDate).Name("release_date");
            Map(track => track.DurationMs).Name("duration_ms");
        }
    }
}
