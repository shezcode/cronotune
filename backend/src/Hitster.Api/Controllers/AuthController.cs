using Hitster.Application.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Hitster.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(IJwtTokenService tokens) : ControllerBase
{
    public sealed record GuestResponse(string Token, Guid PlayerId, string DisplayName);

    [HttpPost("guest")]
    public GuestResponse Guest()
    {
        var playerId = Guid.NewGuid();
        var displayName = GuestNames.Generate();
        return new GuestResponse(tokens.IssueGuestToken(playerId, displayName), playerId, displayName);
    }
}
