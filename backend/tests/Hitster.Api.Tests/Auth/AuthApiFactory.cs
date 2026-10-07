using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hitster.Api.Tests.Auth;

// Boots the real API. Settings go in through UseSetting because Program reads configuration while it
// registers services, before ConfigureAppConfiguration overrides would be applied. Unless a test supplies a
// database, the connection string points nowhere: endpoints that don't touch it never open it.
public sealed class AuthApiFactory : WebApplicationFactory<Program>
{
    public const string JwtKey = "test-signing-key-at-least-32-bytes-long!!";
    public const string JwtIssuer = "hitster-tests";

    public string ConnectionString { get; init; } = "Host=localhost;Database=unused";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("Jwt:Key", JwtKey);
        builder.UseSetting("Jwt:Issuer", JwtIssuer);
    }
}
