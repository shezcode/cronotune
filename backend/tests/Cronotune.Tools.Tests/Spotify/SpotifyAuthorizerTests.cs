using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web;
using Cronotune.Tools.Spotify;
using Cronotune.Tools.Tests.TestInfrastructure;

namespace Cronotune.Tools.Tests.Spotify;

public class SpotifyAuthorizerTests
{
    private readonly StubHttpHandler _http = new StubHttpHandler().WithTokenExchange();

    [Fact]
    public async Task SignIn_AsksSpotifyForAPkceCodeWithPlaylistReadScopes()
    {
        var receiver = new FakeAuthorizationCodeReceiver();

        await NewAuthorizer(receiver).GetAccessTokenAsync();

        var url = receiver.AuthorizeUrl!;
        Assert.Equal("https://accounts.spotify.com/authorize", url.GetLeftPart(UriPartial.Path));
        var query = HttpUtility.ParseQueryString(url.Query);
        Assert.Equal(SpotifyFakes.ClientId, query["client_id"]);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("http://127.0.0.1:8888/callback", query["redirect_uri"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.False(string.IsNullOrEmpty(query["code_challenge"]));
        Assert.False(string.IsNullOrEmpty(query["state"]));
        Assert.Equal(["playlist-read-collaborative", "playlist-read-private"], query["scope"]!.Split(' ').Order());
    }

    [Fact]
    public async Task SignIn_ExchangesTheCodeWithAVerifierMatchingTheChallenge_AndNoClientSecret()
    {
        var receiver = new FakeAuthorizationCodeReceiver();

        var accessToken = await NewAuthorizer(receiver).GetAccessTokenAsync();

        Assert.Equal(SpotifyFakes.AccessToken, accessToken);
        var exchange = Assert.Single(_http.Requests);
        Assert.Equal((HttpMethod.Post, SpotifyFakes.TokenUri), (exchange.Method, exchange.Uri));
        Assert.Null(exchange.Authorization); // PKCE: the verifier replaces the client secret (ADR-0004)

        var form = HttpUtility.ParseQueryString(exchange.Body!);
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.Equal(FakeAuthorizationCodeReceiver.Code, form["code"]);
        Assert.Equal("http://127.0.0.1:8888/callback", form["redirect_uri"]);
        Assert.Equal(SpotifyFakes.ClientId, form["client_id"]);

        var challenge = HttpUtility.ParseQueryString(receiver.AuthorizeUrl!.Query)["code_challenge"];
        Assert.Equal(challenge, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]!))));
    }

    [Fact]
    public async Task SignIn_WithAMismatchedState_IsRejectedWithoutExchangingTheCode()
    {
        var receiver = new FakeAuthorizationCodeReceiver { Callback = _ => new AuthorizationCallback("stolen-code", "forged-state", Error: null) };

        var failure = await Assert.ThrowsAsync<SeederException>(() => NewAuthorizer(receiver).GetAccessTokenAsync());

        Assert.Contains("state", failure.Message);
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task SignIn_WithoutAClientId_ExplainsHowToSetOne_BeforeOpeningTheBrowser()
    {
        var receiver = new FakeAuthorizationCodeReceiver();

        var failure = await Assert.ThrowsAsync<SeederException>(
            () => new SpotifyAuthorizer(new HttpClient(_http), SpotifyFakes.Options(clientId: ""), receiver).GetAccessTokenAsync());

        Assert.Contains("dotnet user-secrets set Spotify:ClientId", failure.Message);
        Assert.Null(receiver.AuthorizeUrl);
    }

    private SpotifyAuthorizer NewAuthorizer(FakeAuthorizationCodeReceiver receiver) =>
        new(new HttpClient(_http), SpotifyFakes.Options(), receiver);

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
