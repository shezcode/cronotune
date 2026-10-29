namespace Cronotune.Application.Abstractions;

// Refresh tokens are random secrets; only a hash is ever stored (spec.md §3.2).
public interface IRefreshTokenStore
{
    // Starts a new login family with a 7-day token.
    Task<string> IssueAsync(Guid userId, CancellationToken cancellationToken = default);

    // Atomically replaces a live token; reuse of a revoked token revokes its entire login family.
    Task<RefreshTokenRotation?> RotateAsync(string rawToken, CancellationToken cancellationToken = default);

    Task RevokeAsync(string rawToken, CancellationToken cancellationToken = default);

    // Retains revoked hashes until the 30-day family cap so cleanup cannot disable reuse detection.
    Task<int> PruneAsync(CancellationToken cancellationToken = default);
}

public sealed record RefreshTokenRotation(Guid UserId, string RefreshToken);
