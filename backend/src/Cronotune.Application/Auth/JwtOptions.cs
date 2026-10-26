using System.Text;

namespace Cronotune.Application.Auth;

// Bound from the Jwt section (Jwt__Key and Jwt__Issuer in the compose files).
public sealed record JwtOptions(string Key, string Issuer)
{
    // HS256 needs a key of at least 256 bits.
    private const int MinimumKeyBytes = 32;

    public void Validate()
    {
        if (Encoding.UTF8.GetByteCount(Key ?? string.Empty) < MinimumKeyBytes)
        {
            throw new InvalidOperationException($"Jwt:Key must be at least {MinimumKeyBytes} bytes long.");
        }

        if (string.IsNullOrWhiteSpace(Issuer))
        {
            throw new InvalidOperationException("Jwt:Issuer is not configured.");
        }
    }
}
