namespace Cronotune.Application.Abstractions;

// Refresh tokens are random secrets; only a hash is ever stored (spec.md §3.2).
public interface IRefreshTokenStore
{
    // Stores a new 7-day token for the user and returns the raw value, which is not recoverable afterwards.
    Task<string> IssueAsync(Guid userId, CancellationToken cancellationToken = default);

    // Revokes a live token and returns its owner; null if it is unknown, expired or already revoked. Atomic, so of
    // concurrent calls with one token exactly one gets the user. Rotation is Consume then Issue; logout is Consume.
    Task<Guid?> ConsumeAsync(string rawToken, CancellationToken cancellationToken = default);
}
