namespace Cronotune.Tools.Spotify;

// The "Spotify" configuration section, set with dotnet user-secrets (spec.md §11.3).
public sealed class SpotifyOptions
{
    public string ClientId { get; set; } = string.Empty;

    // Must match a redirect URI registered on the app in Spotify's developer dashboard, character for character.
    public Uri RedirectUri { get; set; } = new("http://127.0.0.1:8888/callback");
}
