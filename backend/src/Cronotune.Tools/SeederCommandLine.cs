using System.CommandLine;
using Cronotune.Tools.Commands;
using Cronotune.Tools.Deezer;
using Cronotune.Tools.MusicBrainz;
using Cronotune.Tools.Spotify;
using Cronotune.Tools.Wikidata;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Tools;

// The seeder's commands (spec.md §8.1).
public static class SeederCommandLine
{
    public static RootCommand Create(
        SpotifyAuthorizer authorizer, SpotifyPlaylistReader reader, DeezerClient deezer, MusicBrainzClient musicBrainz,
        WikidataClient wikidata, Func<ServiceProvider> catalogue) =>
        new("Builds the Cronotune catalogue from Spotify playlists (spec.md §8)")
        {
            ScrapeCommand.Create(authorizer, reader),
            ImportCommand.Create(),
            MatchCommand.Create(deezer),
            YearsCommand.Create(musicBrainz, wikidata),
            EvaluateCommand.Create(),
            SeedCommand.Create(catalogue),
            VerifyCommand.Create(catalogue),
        };
}
