using Cronotune.Api.Tests.Auth;
using Microsoft.AspNetCore.Hosting;

namespace Cronotune.Api.Tests.Deployment;

// ForwardedHeaders:KnownNetworks: the proxies whose X-Forwarded-For the rate limits believe (docs/deployment.md).
public sealed class ProxyNetworksTests
{
    [Theory]
    [InlineData("172.16.0.0")]
    [InlineData("docker")]
    public void AMalformedProxyNetwork_StopsTheHostAtStartup(string networks)
    {
        using var factory = new AuthApiFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("ForwardedHeaders:KnownNetworks", networks));

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("ForwardedHeaders:KnownNetworks", error.Message);
    }
}
