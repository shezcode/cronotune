using System.Net;
using Cronotune.Api.Tests.Auth;
using Microsoft.AspNetCore.Hosting;

namespace Cronotune.Api.Tests.Deployment;

// Dev mode's inspector reveals every room's mystery track, so only a Development host may run with it on. Turning it
// on anywhere else (a stray DevMode__Enabled in a compose file) must stop the host rather than serve the secrets.
public sealed class DevModeGuardTests
{
    private static HttpClient StartApi(string environment, int? devModeStartingTokens)
    {
        var factory = new AuthApiFactory { DisableBackgroundServices = true, DevModeStartingTokens = devModeStartingTokens }
            .WithWebHostBuilder(builder => builder.UseEnvironment(environment));
        return factory.CreateClient();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void DevModeOutsideDevelopment_StopsTheHostAtStartup(string environment)
    {
        var error = Assert.Throws<InvalidOperationException>(() => StartApi(environment, devModeStartingTokens: 3));

        Assert.Contains("DevMode", error.Message);
    }

    [Fact]
    public async Task Production_WithDevModeOff_StartsAndHidesTheInspector()
    {
        using var client = StartApi("Production", devModeStartingTokens: null);

        var response = await client.GetAsync("/api/dev/rooms/ABCDEF");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void Development_WithDevModeOn_Starts()
    {
        using var client = StartApi("Development", devModeStartingTokens: 3);
    }
}
