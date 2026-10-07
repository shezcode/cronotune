using System.Security.Claims;

namespace Hitster.Api;

// Reads the caller out of the JWT that IJwtTokenService issued (spec.md §3). A guest's player id is its generated
// GUID, a registered user's is the user id; both are the token's sub claim.
public static class ClaimsPrincipalExtensions
{
    public static Guid PlayerId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue("sub") ?? throw new InvalidOperationException("The token has no sub claim."));

    public static string DisplayName(this ClaimsPrincipal user) =>
        user.FindFirstValue("name") ?? throw new InvalidOperationException("The token has no name claim.");

    public static bool IsGuest(this ClaimsPrincipal user) => user.FindFirstValue("typ") == "guest";
}
