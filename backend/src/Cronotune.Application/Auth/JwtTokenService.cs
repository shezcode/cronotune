using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Cronotune.Application.Auth;

public sealed class JwtTokenService : IJwtTokenService
{
    private static readonly TimeSpan GuestLifetime = TimeSpan.FromHours(12);
    private static readonly TimeSpan UserLifetime = TimeSpan.FromMinutes(15);

    private readonly JwtOptions _options;
    private readonly SigningCredentials _credentials;
    private readonly TimeProvider _time;

    public JwtTokenService(JwtOptions options, TimeProvider time)
    {
        options.Validate();
        _options = options;
        _time = time;
        _credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Key)), SecurityAlgorithms.HmacSha256);
    }

    public string IssueGuestToken(Guid identityId, string displayName) =>
        Issue(identityId, displayName, "guest", GuestLifetime);

    public string IssueUserToken(Guid userId, string displayName) =>
        Issue(userId, displayName, "user", UserLifetime);

    private string Issue(Guid subject, string displayName, string type, TimeSpan lifetime)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + lifetime,
            SigningCredentials = _credentials,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = subject.ToString(),
                ["typ"] = type,
                ["name"] = displayName,
            },
        });
    }
}
