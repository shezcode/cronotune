using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Cronotune.Application.Abstractions;
using Cronotune.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cronotune.Infrastructure.Identity;

internal sealed class RefreshTokenStore(CronotuneDbContext context, TimeProvider time) : IRefreshTokenStore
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

    public async Task<Guid?> ConsumeAsync(string rawToken, CancellationToken cancellationToken = default)
    {
        var hash = Hash(rawToken);
        var now = time.GetUtcNow().UtcDateTime;

        // One conditional UPDATE: a second concurrent request matches no live row.
        var revoked = await context.RefreshTokens
            .Where(token => token.TokenHash == hash && token.RevokedAt == null && token.ExpiresAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(token => token.RevokedAt, now), cancellationToken);
        if (revoked == 0)
        {
            return null;
        }

        return await context.RefreshTokens
            .Where(token => token.TokenHash == hash)
            .Select(token => (Guid?)token.UserId)
            .SingleAsync(cancellationToken);
    }

    // Hex SHA-256. The tokens are 256 random bits, so a fast unsalted hash is enough to keep a leaked table useless.
    internal static string Hash(string rawToken) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));
}
