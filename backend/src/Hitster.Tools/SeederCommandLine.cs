using System.CommandLine;
using Hitster.Tools.Commands;
using Hitster.Tools.Deezer;
using Hitster.Tools.MusicBrainz;
using Hitster.Tools.Spotify;
using Hitster.Tools.Wikidata;
using Microsoft.Extensions.DependencyInjection;

namespace Hitster.Tools;

// The seeder's commands (spec.md §8.1).
public static class SeederCommandLine
{
    public static RootCommand Create(
        SpotifyAuthorizer authorizer, SpotifyPlaylistReader reader, DeezerClient deezer, MusicBrainzClient musicBrainz,
        WikidataClient wikidata, Func<ServiceProvider> catalogue) =>
        new("Builds the Hitster catalogue from Spotify playlists (spec.md §8)")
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
