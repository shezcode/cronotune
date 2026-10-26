using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Cronotune.Application.Auth;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Cronotune.Api.Tests.Auth;

// POST /api/auth/guest (spec.md §3.1, §6).
public sealed class GuestTokenTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private record GuestResponse(string Token, Guid PlayerId, string DisplayName);

    private async Task<GuestResponse> RequestGuestAsync()
    {
        var response = await factory.CreateClient().PostAsync("/api/auth/guest", content: null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<GuestResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
    }

    [Fact]
    public async Task Guest_ReturnsATokenWhosePlayerIdIsTheSubject()
    {
        var guest = await RequestGuestAsync();

        var jwt = new JsonWebToken(guest.Token);
        Assert.NotEqual(Guid.Empty, guest.PlayerId);
        Assert.Equal(guest.PlayerId.ToString(), jwt.Subject);
        Assert.Equal("guest", jwt.GetClaim("typ").Value);
        Assert.Equal(guest.DisplayName, jwt.GetClaim("name").Value);
    }

    [Fact]
    public async Task Guest_TokenIsSignedWithTheConfiguredKeyAndLastsTwelveHours()
    {
        var guest = await RequestGuestAsync();

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(guest.Token, new TokenValidationParameters
        {
            IssuerSigningKey = new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(AuthApiFactory.JwtKey)),
            ValidIssuer = AuthApiFactory.JwtIssuer,
            ValidateAudience = false,
        });

        Assert.True(result.IsValid, result.Exception?.Message);
        var jwt = (JsonWebToken)result.SecurityToken;
        Assert.Equal(TimeSpan.FromHours(12), jwt.ValidTo - jwt.ValidFrom);
    }

    [Fact]
    public async Task Guest_DisplayNameIsAnAdjectiveAndNounFromTheWordLists()
    {
        var guest = await RequestGuestAsync();

        var words = guest.DisplayName.Split(' ');
        Assert.Equal(2, words.Length);
        Assert.Contains(words[0], GuestNames.Adjectives);
        Assert.Contains(words[1], GuestNames.Nouns);
    }

    [Fact]
    public async Task Guest_EachRequestGetsANewIdentity()
    {
        var first = await RequestGuestAsync();
        var second = await RequestGuestAsync();

        Assert.NotEqual(first.PlayerId, second.PlayerId);
    }
}
