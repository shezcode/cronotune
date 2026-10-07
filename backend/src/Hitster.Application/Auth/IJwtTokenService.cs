namespace Hitster.Application.Auth;

public interface IJwtTokenService
{
    // A 12-hour token with sub = playerId and typ = "guest" (spec.md §3.1).
    string IssueGuestToken(Guid playerId, string displayName);
}
