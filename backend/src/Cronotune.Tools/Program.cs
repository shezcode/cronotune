using Cronotune.Infrastructure;
using Cronotune.Tools;
using Cronotune.Tools.Deezer;
using Cronotune.Tools.MusicBrainz;
using Cronotune.Tools.Spotify;
using Cronotune.Tools.Wikidata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

var configuration = new ConfigurationBuilder()
    .AddUserSecrets<Program>()
    .AddEnvironmentVariables()
    .Build();
var spotify = configuration.GetSection("Spotify").Get<SpotifyOptions>() ?? new SpotifyOptions();

using var http = new HttpClient();
var commandLine = SeederCommandLine.Create(
    new SpotifyAuthorizer(http, spotify, new LoopbackAuthorizationCodeReceiver(spotify.RedirectUri, Console.Out)),
    new SpotifyPlaylistReader(http),
    new DeezerClient(http),
    new MusicBrainzClient(http),
    new WikidataClient(http),
    () => new ServiceCollection().AddCronotuneInfrastructure(configuration).BuildServiceProvider());
return await commandLine.Parse(args).InvokeAsync();
