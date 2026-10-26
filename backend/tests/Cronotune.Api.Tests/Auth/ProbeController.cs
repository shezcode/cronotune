using Cronotune.Api;
using Microsoft.AspNetCore.Mvc;

namespace Cronotune.Api.Tests.Auth;

// Test-only endpoints, added to the API under test by BearerAuthenticationTests. Neither carries an
// [Authorize] attribute: that they still demand a token shows the API's default is "authenticated".
[ApiController]
public sealed class ProbeController : ControllerBase
{
    public sealed record Caller(Guid PlayerId, string DisplayName, bool IsGuest);

    [HttpGet("api/test-probe")]
    public Caller Get() => new(User.IdentityId(), User.DisplayName(), User.IsGuest());

    // SignalR sends its token in the query string; the hub path prefix is what enables that.
    [HttpGet("hubs/test-probe")]
    public Caller GetUnderHubsPath() => Get();
}
