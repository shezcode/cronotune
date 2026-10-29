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
    private static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromDays(30);

    public async Task<string> IssueAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var raw = AddToken(userId, now, now);
        await context.SaveChangesAsync(cancellationToken);
        return raw;
    }

    public async Task<RefreshTokenRotation?> RotateAsync(string rawToken, CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var family = await LockFamilyAsync(rawToken, cancellationToken);
        if (family is null)
            return null;

        var token = await context.RefreshTokens.AsNoTracking()
            .SingleAsync(token => token.TokenHash == Hash(rawToken), cancellationToken);
        var now = time.GetUtcNow().UtcDateTime;
        if (token.RevokedAt is not null)
        {
            await RevokeFamilyAsync(family.Id, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }
        if (token.ExpiresAt <= now || token.SessionStartedAt + AbsoluteLifetime <= now)
            return null;

        await context.RefreshTokens.Where(candidate => candidate.Id == token.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(candidate => candidate.RevokedAt, now), cancellationToken);
        var raw = AddToken(token.UserId, token.SessionStartedAt, now, token.FamilyId);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RefreshTokenRotation(token.UserId, raw);
    }

    public async Task RevokeAsync(string rawToken, CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var family = await LockFamilyAsync(rawToken, cancellationToken);
        if (family is null)
            return;

        await RevokeFamilyAsync(family.Id, time.GetUtcNow().UtcDateTime, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public Task<int> PruneAsync(CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var sessionCutoff = now - AbsoluteLifetime;
        // Lock roots before deleting children, skipping families that are currently rotating or being revoked.
        var families = context.RefreshTokens.FromSql($"""
            SELECT * FROM refresh_tokens
            WHERE id = family_id AND (session_started_at <= {sessionCutoff} OR expires_at <= {now})
            FOR UPDATE SKIP LOCKED
            """).Select(token => token.Id);
        return context.RefreshTokens
            .Where(token => families.Contains(token.FamilyId)
                && (token.SessionStartedAt <= sessionCutoff || token.RevokedAt == null && token.ExpiresAt <= now))
            .ExecuteDeleteAsync(cancellationToken);
    }

    // The first token is the family's lock row, so a replay cannot miss a concurrently issued replacement.
    private Task<RefreshToken?> LockFamilyAsync(string rawToken, CancellationToken cancellationToken) =>
        context.RefreshTokens.FromSql($"""
            SELECT * FROM refresh_tokens
            WHERE id = (SELECT family_id FROM refresh_tokens WHERE token_hash = {Hash(rawToken)})
            FOR UPDATE
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    private Task<int> RevokeFamilyAsync(Guid familyId, DateTime now, CancellationToken cancellationToken) =>
        context.RefreshTokens.Where(token => token.FamilyId == familyId && token.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(token => token.RevokedAt, now), cancellationToken);

    private string AddToken(Guid userId, DateTime sessionStartedAt, DateTime now, Guid? familyId = null)
    {
        var raw = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var id = Guid.NewGuid();
        var expiresAt = now + Lifetime;
        var sessionExpiresAt = sessionStartedAt + AbsoluteLifetime;
        context.RefreshTokens.Add(new RefreshToken
        {
            Id = id,
            UserId = userId,
            FamilyId = familyId ?? id,
            SessionStartedAt = sessionStartedAt,
            TokenHash = Hash(raw),
            ExpiresAt = expiresAt < sessionExpiresAt ? expiresAt : sessionExpiresAt,
        });
        return raw;
    }

    // Hex SHA-256. The tokens are 256 random bits, so a fast unsalted hash is enough to keep a leaked table useless.
    internal static string Hash(string rawToken) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));
}
