using Cronotune.Api.Tests.Auth;

namespace Cronotune.Api.Tests.Deployment;

// A short signing key must stop the host at startup, not surface later as a 500 on every token issuance.
public sealed class JwtKeyStartupTests
{
    [Theory]
    [InlineData("0123456789abcdef")] // 16 bytes
    [InlineData("")]
    public void AShortJwtKey_StopsTheHostAtStartup(string key)
    {
        using var factory = new AuthApiFactory().WithWebHostBuilder(builder => builder.UseSetting("Jwt:Key", key));

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("Jwt:Key", error.Message);
    }

    [Fact]
    public void ABlankJwtIssuer_StopsTheHostAtStartup()
    {
        using var factory = new AuthApiFactory().WithWebHostBuilder(builder => builder.UseSetting("Jwt:Issuer", " "));

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("Jwt:Issuer", error.Message);
    }
}
