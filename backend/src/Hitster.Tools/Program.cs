using Hitster.Tools;
using Hitster.Tools.Spotify;
using Microsoft.Extensions.Configuration;

var configuration = new ConfigurationBuilder()
    .AddUserSecrets<Program>()
    .AddEnvironmentVariables()
    .Build();
var spotify = configuration.GetSection("Spotify").Get<SpotifyOptions>() ?? new SpotifyOptions();

using var http = new HttpClient();
var commandLine = SeederCommandLine.Create(
    new SpotifyAuthorizer(http, spotify, new LoopbackAuthorizationCodeReceiver(spotify.RedirectUri, Console.Out)),
    new SpotifyPlaylistReader(http));
return await commandLine.Parse(args).InvokeAsync();
