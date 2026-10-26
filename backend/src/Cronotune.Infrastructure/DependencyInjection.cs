using System.Net;
using Cronotune.Application.Abstractions;
using Cronotune.Application.Game;
using Cronotune.Infrastructure.ExternalServices;
using Cronotune.Infrastructure.Identity;
using Cronotune.Infrastructure.Persistence;
using Cronotune.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Polly;

namespace Cronotune.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddCronotuneInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // "Default" matches ConnectionStrings__Default in both the dev and production compose files.
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Connection string 'Default' is not configured.");

        services.AddDbContext<CronotuneDbContext>(options => options.UseCronotuneDatabase(connectionString));
        services.AddScoped<ITrackRepository, TrackRepository>();
        services.AddScoped<IDeckRepository, DeckRepository>();
        services.AddScoped<IGameResultRepository, GameResultRepository>();
        services.AddScoped<IGameSessionRepository, GameSessionRepository>();
        services.AddScoped<IRefreshTokenStore, RefreshTokenStore>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddMemoryCache();
        // Preview fetching runs under a room lock; a provider outage must not hold it for the default 100 s.
        services.AddHttpClient<DeezerPreviewResolver>(http => http.Timeout = TimeSpan.FromSeconds(5))
            .AddResilienceHandler("deezer", (pipeline, context) => pipeline.AddCircuitBreaker(DeezerCircuit(
                context.ServiceProvider.GetRequiredService<ILogger<DeezerPreviewResolver>>())));
        services.AddSingleton<PreviewAudioCache>();
        services.AddScoped<AudioTokenService>();
        services.AddScoped<IAudioTokenIssuer>(sp => sp.GetRequiredService<AudioTokenService>());

        // Stores only: sign-in, tokens and password policy are the API's concern (spec.md §3.2, step 4.2).
        // UserManager needs logging; AddLogging is idempotent, so hosts that already registered it are unaffected.
        services.AddLogging();
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<CronotuneDbContext>();

        return services;
    }

    // Deezer is our only audio source (ADR-0002) and rate-limits by IP. After repeated refusals, stop asking for a
    // while: issuance short-circuits to "no audio" instead of adding to the pressure every round.
    private static HttpCircuitBreakerStrategyOptions DeezerCircuit(ILogger logger) => new()
    {
        // Downloads run on their own budget, never a caller's token, so a cancellation here is always a timeout.
        ShouldHandle = arguments => ValueTask.FromResult(HttpClientResiliencePredicates.IsTransient(arguments.Outcome)
            || arguments.Outcome.Result?.StatusCode == HttpStatusCode.Forbidden
            || arguments.Outcome.Exception is OperationCanceledException),
        FailureRatio = 0.5,
        MinimumThroughput = 4,
        SamplingDuration = TimeSpan.FromSeconds(30),
        BreakDuration = TimeSpan.FromSeconds(30),
        OnOpened = arguments =>
        {
            logger.LogWarning("Deezer keeps failing; skipping audio for {BreakDuration}.", arguments.BreakDuration);
            return ValueTask.CompletedTask;
        },
    };
}
