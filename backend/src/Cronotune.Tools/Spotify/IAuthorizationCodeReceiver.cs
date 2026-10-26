namespace Cronotune.Tools.Spotify;

// Shows the person the sign-in URL and returns what Spotify sends back to the redirect URI.
public interface IAuthorizationCodeReceiver
{
    Task<AuthorizationCallback> ReceiveAsync(Uri authorizeUrl, CancellationToken cancellationToken);
}

public sealed record AuthorizationCallback(string? Code, string? State, string? Error);
