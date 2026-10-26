using System.Net;
using Cronotune.Api.Tests.Auth;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Cronotune.Api.Tests.Deployment;

// Cors__AllowedOrigins (spec.md §11.3): exact origins only, never "*", which breaks credentialed SignalR.
public sealed class CorsTests
{
    private const string Allowed = "https://cronotune.example.com";

    private static WebApplicationFactory<Program> FactoryWithOrigins(string? origins, string environment = "Development") =>
        new AuthApiFactory().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            if (origins is not null)
            {
                builder.UseSetting("Cors:AllowedOrigins", origins);
            }
        });

    private static async Task<HttpResponseMessage> PreflightAsync(WebApplicationFactory<Program> factory, string path, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        return await factory.CreateClient().SendAsync(request);
    }

    [Theory]
    [InlineData("/api/auth/guest")]
    [InlineData("/hubs/game/negotiate")]
    public async Task AnAllowedOrigin_IsGrantedWithCredentials(string path)
    {
        using var factory = FactoryWithOrigins($"https://other.example.com, {Allowed}");

        var response = await PreflightAsync(factory, path, Allowed);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(Allowed, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Equal("true", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Credentials")));
    }

    [Fact]
    public async Task AnOriginNotInTheList_IsNotGranted()
    {
        using var factory = FactoryWithOrigins(Allowed);

        var preflight = await PreflightAsync(factory, "/api/auth/guest", "https://evil.example.com");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/guest");
        request.Headers.Add("Origin", "https://evil.example.com");
        var actual = await factory.CreateClient().SendAsync(request);

        Assert.False(preflight.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(actual.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task WithNoOriginsConfigured_NoCrossOriginRequestIsGranted()
    {
        using var factory = FactoryWithOrigins(null);

        var response = await PreflightAsync(factory, "/api/auth/guest", Allowed);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public void ATrailingSlash_IsDropped_SoTheOriginHeaderStillMatches()
    {
        using var factory = FactoryWithOrigins($"{Allowed}/");

        Assert.Equal([Allowed], DefaultPolicy(factory).Origins);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("https://*.example.com")]
    [InlineData("cronotune.example.com")]
    [InlineData("https://cronotune.example.com/game")]
    public void AWildcardOrMalformedOrigin_StopsTheHostAtStartup(string origins)
    {
        using var factory = FactoryWithOrigins(origins);

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("Cors:AllowedOrigins", error.Message);
    }

    // A config assertion, not a review note: booted as Production with only the committed appsettings files (the
    // compose file adds exact origins through the environment, and the startup check above refuses a wildcard there).
    [Fact]
    public void TheCommittedProductionSettings_ConfigureNoWildcardOrigin()
    {
        using var factory = FactoryWithOrigins(null, environment: "Production");

        Assert.DoesNotContain(DefaultPolicy(factory).Origins, origin => origin.Contains('*'));
        Assert.False(DefaultPolicy(factory).AllowAnyOrigin);
    }

    private static CorsPolicy DefaultPolicy(WebApplicationFactory<Program> factory)
    {
        var options = factory.Services.GetRequiredService<IOptions<CorsOptions>>().Value;
        return options.GetPolicy(options.DefaultPolicyName)!;
    }

}
