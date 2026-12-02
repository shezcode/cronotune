using System.Net;
using Cronotune.Application.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Cronotune.Api.Tests.Auth;

// Boots the real API. Settings go in through UseSetting because Program reads configuration while it
// registers services, before ConfigureAppConfiguration overrides would be applied. Unless a test supplies a
// database, the connection string points nowhere: endpoints that don't touch it never open it.
public sealed class AuthApiFactory : WebApplicationFactory<Program>
{
    public const string JwtKey = "test-signing-key-at-least-32-bytes-long!!";
    public const string JwtIssuer = "cronotune-tests";

    public string ConnectionString { get; init; } = "Host=localhost;Database=unused";

    public TimeProvider? Time { get; init; }

    public bool DisableBackgroundServices { get; init; }

    public Func<HttpMessageHandler>? PreviewHandler { get; init; }

    // Non-null turns dev mode on with this starting allowance.
    public int? DevModeStartingTokens { get; init; }

    public Func<IGameResultRepository, IGameResultRepository>? WrapGameResults { get; init; }

    // Off, every rate limit is raised out of reach: TestServer gives each request the same (null) client address,
    // so the suite would otherwise share one bucket per policy.
    public bool EnforceRateLimits { get; init; }

    // TestServer connections have no address. A request carrying this header arrives from that address instead, as
    // if a proxy (or a client) at that IP had connected.
    public const string RemoteIpHeader = "X-Test-Remote-Ip";

    // Likewise, TestServer connections arrive on no port. A request carrying this header arrives on that local port.
    public const string LocalPortHeader = "X-Test-Local-Port";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter, RemoteIpFromHeader>());

        if (DisableBackgroundServices)
        {
            builder.ConfigureTestServices(services => services.RemoveAll<Microsoft.Extensions.Hosting.IHostedService>());
        }

        if (WrapGameResults is not null)
        {
            builder.ConfigureTestServices(services =>
            {
                var registration = services.Single(descriptor => descriptor.ServiceType == typeof(IGameResultRepository));
                services.Remove(registration);
                services.AddScoped(provider => WrapGameResults((IGameResultRepository)
                    ActivatorUtilities.CreateInstance(provider, registration.ImplementationType!)));
            });
        }

        if (PreviewHandler is not null)
        {
            builder.ConfigureTestServices(services => services
                .AddHttpClient<Cronotune.Infrastructure.ExternalServices.DeezerPreviewResolver>()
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

        if (!EnforceRateLimits)
        {
            foreach (var policy in RateLimitPolicies.All)
            {
                builder.UseSetting($"RateLimits:{policy}:PermitLimit", int.MaxValue.ToString());
            }
        }
    }
}

file sealed class RemoteIpFromHeader : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            if (context.Request.Headers[AuthApiFactory.RemoteIpHeader] is { Count: > 0 } address)
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(address!);
            }

            if (context.Request.Headers[AuthApiFactory.LocalPortHeader] is { Count: > 0 } port)
            {
                context.Connection.LocalPort = int.Parse(port!);
            }

            return nextMiddleware(context);
        });
        next(app);
    };
}
