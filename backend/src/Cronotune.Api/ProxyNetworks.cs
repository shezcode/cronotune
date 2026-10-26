using System.Net;

namespace Cronotune.Api;

// ForwardedHeaders:KnownNetworks (comma-separated CIDRs): the addresses whose X-Forwarded-For is believed. In
// production the API's peer is the client container's nginx, which got the request from Nginx Proxy Manager, both on
// Docker networks; the middleware walks X-Forwarded-For from the right past every trusted hop, so the first address
// outside these networks is the client, and anything a browser wrote further left is ignored. Without this, every
// request comes from nginx and the rate limits (RateLimitPolicies) put everyone in one bucket. Loopback is always
// trusted (the ng serve proxy in development). Read eagerly, so a malformed entry stops the host at startup.
public static class ProxyNetworks
{
    private const string Key = "ForwardedHeaders:KnownNetworks";

    public static IPNetwork[] Read(IConfiguration configuration) =>
        (configuration[Key] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(network => IPNetwork.TryParse(network, out var parsed)
                ? parsed
                : throw new InvalidOperationException($"{Key} entries must be CIDR ranges like 172.16.0.0/12, not {network}"))
            .ToArray();
}
