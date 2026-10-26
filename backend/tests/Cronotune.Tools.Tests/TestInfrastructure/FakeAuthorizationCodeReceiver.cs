using System.Web;
using Cronotune.Tools.Spotify;

namespace Cronotune.Tools.Tests.TestInfrastructure;

// Stands in for the browser and the loopback listener: "signs in" by echoing the request's state with a fixed code.
public sealed class FakeAuthorizationCodeReceiver : IAuthorizationCodeReceiver
{
    public const string Code = "auth-code-123";

    public Uri? AuthorizeUrl { get; private set; }

    // Overrides what Spotify "sends back"; null echoes the state from the authorize URL, as Spotify does.
    public Func<string?, AuthorizationCallback>? Callback { get; init; }

    public Task<AuthorizationCallback> ReceiveAsync(Uri authorizeUrl, CancellationToken cancellationToken)
    {
        AuthorizeUrl = authorizeUrl;
        var state = HttpUtility.ParseQueryString(authorizeUrl.Query)["state"];
        return Task.FromResult(Callback?.Invoke(state) ?? new AuthorizationCallback(Code, state, Error: null));
    }
}
