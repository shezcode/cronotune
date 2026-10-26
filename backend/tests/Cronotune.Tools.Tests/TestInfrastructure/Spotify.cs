using Cronotune.Tools.Spotify;

namespace Cronotune.Tools.Tests.TestInfrastructure;

public static class SpotifyFakes
{
    public const string ClientId = "client-id-abc";
    public const string AccessToken = "access-token-xyz";
    public const string TokenUri = "https://accounts.spotify.com/api/token";

    public static SpotifyOptions Options(string clientId = ClientId) => new() { ClientId = clientId };

    public static StubHttpHandler WithTokenExchange(this StubHttpHandler handler) =>
        handler.Respond(HttpMethod.Post, TokenUri,
            $$"""{ "access_token": "{{AccessToken}}", "token_type": "Bearer", "expires_in": 3600, "scope": "playlist-read-private" }""");
}
