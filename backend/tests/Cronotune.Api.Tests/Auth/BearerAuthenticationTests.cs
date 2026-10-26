using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Cronotune.Api.Tests.Auth;

// JWT bearer authentication (spec.md §6: non-auth endpoints need a guest or user token; §7: SignalR passes
// it as an access_token query parameter).
public sealed class BearerAuthenticationTests : IDisposable
{
    private record GuestResponse(string Token, Guid PlayerId, string DisplayName);

    private record Caller(Guid PlayerId, string DisplayName, bool IsGuest);

    private readonly WebApplicationFactory<Program> _factory = new AuthApiFactory().WithWebHostBuilder(builder =>
        builder.ConfigureServices(services =>
            services.AddControllers().AddApplicationPart(typeof(ProbeController).Assembly)));

    public void Dispose() => _factory.Dispose();

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static string TokenWith(DateTime expires, string key = AuthApiFactory.JwtKey) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = AuthApiFactory.JwtIssuer,
            NotBefore = expires.AddMinutes(-15),
            Expires = expires,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["typ"] = "guest", ["name"] = "X Y" },
        });

    private async Task<HttpStatusCode> GetStatusAsync(string url, string? bearer = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        return (await _factory.CreateClient().SendAsync(request)).StatusCode;
    }

    private async Task<GuestResponse> NewGuestAsync()
    {
        var response = await _factory.CreateClient().PostAsync("/api/auth/guest", content: null);
        return (await response.Content.ReadFromJsonAsync<GuestResponse>(Web))!;
    }

    [Fact]
    public async Task WithoutAToken_ReturnsUnauthorized()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await GetStatusAsync("/api/test-probe"));
    }

    [Fact]
    public async Task WithAGuestToken_ReachesTheEndpointAndExposesTheCaller()
    {
        var guest = await NewGuestAsync();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/test-probe");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", guest.Token);

        var response = await _factory.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var caller = (await response.Content.ReadFromJsonAsync<Caller>(Web))!;
        Assert.Equal(new Caller(guest.PlayerId, guest.DisplayName, IsGuest: true), caller);
    }

    [Fact]
    public async Task WithAnExpiredOrForgedToken_ReturnsUnauthorized()
    {
        Assert.Equal(HttpStatusCode.Unauthorized,
            await GetStatusAsync("/api/test-probe", TokenWith(DateTime.UtcNow.AddSeconds(-5))));
        Assert.Equal(HttpStatusCode.Unauthorized,
            await GetStatusAsync("/api/test-probe", TokenWith(DateTime.UtcNow.AddHours(1), key: "a-different-key-of-at-least-32-bytes!!")));
    }

    [Fact]
    public async Task OnTheHubPath_AcceptsTheTokenAsAQueryParameter()
    {
        var guest = await NewGuestAsync();

        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync($"/hubs/test-probe?access_token={guest.Token}"));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetStatusAsync("/hubs/test-probe"));
    }

    [Fact]
    public async Task OutsideTheHubPath_IgnoresTheQueryParameter()
    {
        var guest = await NewGuestAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, await GetStatusAsync($"/api/test-probe?access_token={guest.Token}"));
    }

    [Fact]
    public async Task TheAuthEndpointsStayOpen()
    {
        var response = await _factory.CreateClient().PostAsync("/api/auth/guest", content: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
