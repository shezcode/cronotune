namespace Cronotune.Api;

// Cors:AllowedOrigins (Cors__AllowedOrigins in the environment, spec.md §11.3): exact origins, comma-separated.
// Read eagerly like the JWT settings, so a bad value stops the host at startup instead of failing in the browser.
public static class CorsOrigins
{
    private const string Key = "Cors:AllowedOrigins";

    public static string[] Read(IConfiguration configuration) =>
        (configuration[Key] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Parse)
            .ToArray();

    private static string Parse(string origin)
    {
        // Never a wildcard: SignalR sends credentials, and a "*" policy can't allow them (spec.md §11.3).
        if (origin.Contains('*'))
        {
            throw new InvalidOperationException($"{Key} must list exact origins, not a wildcard: {origin}");
        }

        // The browser's Origin header is scheme://host[:port] with no path, so anything else would never match.
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || uri.AbsolutePath != "/"
            || uri.Query.Length > 0)
        {
            throw new InvalidOperationException($"{Key} entries must look like https://cronotune.example.com, not {origin}");
        }

        return uri.GetLeftPart(UriPartial.Authority);
    }
}
