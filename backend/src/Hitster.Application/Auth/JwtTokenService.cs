using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Hitster.Application.Auth;

public sealed class JwtTokenService : IJwtTokenService
{
    private static readonly TimeSpan GuestLifetime = TimeSpan.FromHours(12);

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

    public string IssueGuestToken(Guid playerId, string displayName)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + GuestLifetime,
            SigningCredentials = _credentials,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = playerId.ToString(),
                ["typ"] = "guest",
                ["name"] = displayName,
            },
        });
    }
}
