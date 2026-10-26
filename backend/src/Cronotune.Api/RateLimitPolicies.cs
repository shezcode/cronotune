using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Cronotune.Api;

// Per-client-IP fixed windows on the endpoints that anyone can hammer (issue #56). Each policy is one bucket per IP,
// shared by every endpoint that names it. RateLimits:<policy>:PermitLimit and :Window override the defaults.
public static class RateLimitPolicies
{
    // Login and register: password guessing and account enumeration.
    public const string Auth = "auth";

    // Guest tokens are free, and each one can create rooms. Looser than Auth: a party behind one NAT fetches a token
    // per phone.
    public const string Guest = "guest";

    // Each room is a live session and a game_sessions row.
    public const string RoomCreation = "room-creation";

    // Lookup and join: a room code can be guessed.
    public const string RoomAccess = "room-access";

    private sealed record Limit(int PermitLimit, TimeSpan Window);

    private static readonly Dictionary<string, Limit> Defaults = new()
    {
        [Auth] = new Limit(10, TimeSpan.FromMinutes(1)),
        [Guest] = new Limit(20, TimeSpan.FromMinutes(1)),
        [RoomCreation] = new Limit(10, TimeSpan.FromMinutes(1)),
        [RoomAccess] = new Limit(60, TimeSpan.FromMinutes(1)),
    };

    public static IReadOnlyCollection<string> All => Defaults.Keys;

    public static IServiceCollection AddCronotuneRateLimits(this IServiceCollection services, IConfiguration configuration) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            foreach (var (policy, fallback) in Defaults)
            {
                var section = configuration.GetSection($"RateLimits:{policy}");
                var limit = new Limit(
                    section.GetValue("PermitLimit", fallback.PermitLimit),
                    section.GetValue("Window", fallback.Window));
                options.AddPolicy(policy, context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? string.Empty,
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = limit.PermitLimit, Window = limit.Window }));
            }
        });
}
