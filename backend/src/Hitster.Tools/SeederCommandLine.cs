using System.CommandLine;
using Hitster.Tools.Commands;
using Hitster.Tools.Deezer;
using Hitster.Tools.Spotify;

namespace Hitster.Tools;

// The seeder's commands (spec.md §8.1). seed and verify arrive in steps 3.4 and 3.5.
public static class SeederCommandLine
{
    public static RootCommand Create(SpotifyAuthorizer authorizer, SpotifyPlaylistReader reader, DeezerClient deezer) =>
        new("Builds the Hitster catalogue from Spotify playlists (spec.md §8)")
        {
            ScrapeCommand.Create(authorizer, reader),
            MatchCommand.Create(deezer),
        };
}
