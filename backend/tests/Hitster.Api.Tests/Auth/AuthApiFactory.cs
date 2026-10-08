using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hitster.Api.Tests.Auth;

// Boots the real API. Settings go in through UseSetting because Program reads configuration while it
// registers services, before ConfigureAppConfiguration overrides would be applied. The connection string
// points nowhere: endpoints that don't touch the database never open it.
public sealed class AuthApiFactory : WebApplicationFactory<Program>
{
    public const string JwtKey = "test-signing-key-at-least-32-bytes-long!!";
    public const string JwtIssuer = "hitster-tests";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", "Host=localhost;Database=unused");
        builder.UseSetting("Jwt:Key", JwtKey);
        builder.UseSetting("Jwt:Issuer", JwtIssuer);
    }
}
