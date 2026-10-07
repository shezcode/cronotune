using System.CommandLine;
using Hitster.Tools.Commands;
using Hitster.Tools.Spotify;

namespace Hitster.Tools;

// The seeder's commands (spec.md §8.1). match, seed and verify arrive in steps 3.2–3.5.
public static class SeederCommandLine
{
    public static RootCommand Create(SpotifyAuthorizer authorizer, SpotifyPlaylistReader reader) =>
        new("Builds the Hitster catalogue from Spotify playlists (spec.md §8)")
        {
            ScrapeCommand.Create(authorizer, reader),
        };
}
