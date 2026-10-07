using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Hitster.Application.Abstractions;
using Hitster.Infrastructure.Persistence;

namespace Hitster.Infrastructure.Identity;

internal sealed class RefreshTokenStore(HitsterDbContext context, TimeProvider time) : IRefreshTokenStore
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    public async Task<string> IssueAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var raw = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        context.RefreshTokens.Add(new RefreshToken
        {
            UserId = userId,
            TokenHash = Hash(raw),
            ExpiresAt = time.GetUtcNow().UtcDateTime + Lifetime,
        });
        await context.SaveChangesAsync(cancellationToken);
        return raw;
    }

    // Hex SHA-256. The tokens are 256 random bits, so a fast unsalted hash is enough to keep a leaked table useless.
    internal static string Hash(string rawToken) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));
}
