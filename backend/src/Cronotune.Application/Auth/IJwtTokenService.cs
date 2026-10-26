namespace Cronotune.Application.Auth;

public interface IJwtTokenService
{
    // A 12-hour token with sub = the guest's identity id and typ = "guest" (spec.md §3.1).
    string IssueGuestToken(Guid identityId, string displayName);

    // A 15-minute access token with sub = userId and typ = "user" (spec.md §3.2).
    string IssueUserToken(Guid userId, string displayName);
}
