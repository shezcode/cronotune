using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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

    public TimeProvider? Time { get; init; }

    public bool DisableBackgroundServices { get; init; }

    public Func<HttpMessageHandler>? PreviewHandler { get; init; }

    // Non-null turns dev mode on with this starting allowance.
    public int? DevModeStartingTokens { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        if (DisableBackgroundServices)
        {
            builder.ConfigureTestServices(services => services.RemoveAll<Microsoft.Extensions.Hosting.IHostedService>());
        }

        if (PreviewHandler is not null)
        {
            builder.ConfigureTestServices(services => services
                .AddHttpClient<Hitster.Infrastructure.ExternalServices.DeezerPreviewResolver>()
                .ConfigurePrimaryHttpMessageHandler(PreviewHandler));
        }

        if (Time is not null)
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(Time);
            });
        }

        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("Jwt:Key", JwtKey);
        builder.UseSetting("Jwt:Issuer", JwtIssuer);
        // The factory runs as Development, whose appsettings turn dev mode on; tests opt in instead.
        builder.UseSetting("DevMode:Enabled", (DevModeStartingTokens is not null).ToString());
        builder.UseSetting("DevMode:StartingTokens", (DevModeStartingTokens ?? 0).ToString());
    }
}
