using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Cronotune.Tools.Spotify;

// Signs in as the developer with Authorization Code + PKCE (docs/adr/0004): Spotify only returns a playlist's tracks
// to its owner or a collaborator, so client credentials can't read them. No secret or refresh token is stored.
public sealed class SpotifyAuthorizer(HttpClient http, SpotifyOptions options, IAuthorizationCodeReceiver receiver)
{
    private const string AuthorizeEndpoint = "https://accounts.spotify.com/authorize";
    private const string TokenEndpoint = "https://accounts.spotify.com/api/token";
    private const string Scopes = "playlist-read-private playlist-read-collaborative";

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.ClientId))
        {
            throw new SeederException(
                "Spotify:ClientId is not set. Copy it from your app in Spotify's developer dashboard, then run: "
                + "dotnet user-secrets set Spotify:ClientId <client-id> --project src/Cronotune.Tools");
        }

        var verifier = RandomBase64Url(32);
        var state = RandomBase64Url(16);
        var redirectUri = options.RedirectUri.ToString();
        var query = string.Join('&', new Dictionary<string, string>
        {
            ["client_id"] = options.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = redirectUri,
            ["code_challenge_method"] = "S256",
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["scope"] = Scopes,
            ["state"] = state,
        }.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"));

        var callback = await receiver.ReceiveAsync(new Uri($"{AuthorizeEndpoint}?{query}"), cancellationToken);
        if (callback.Error is not null)
        {
            throw new SeederException($"Spotify sign-in failed: {callback.Error}.");
        }

        if (callback.State != state || callback.Code is null)
        {
            throw new SeederException("Spotify's redirect didn't carry this sign-in's state, so its code was not used. Try again.");
        }

        using var response = await http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = callback.Code,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = options.ClientId,
            ["code_verifier"] = verifier,
        }), cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new SeederException($"Spotify's token exchange failed with {(int)response.StatusCode}: {body}");
        }

        var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken);
        return token?.AccessToken ?? throw new SeederException("Spotify's token response had no access_token.");
    }

    private static string RandomBase64Url(int byteCount) => Base64Url(RandomNumberGenerator.GetBytes(byteCount));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string? AccessToken);
}
