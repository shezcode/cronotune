namespace Hitster.Application.Abstractions;

// Refresh tokens are random secrets; only a hash is ever stored (spec.md §3.2).
public interface IRefreshTokenStore
{
    // Stores a new 7-day token for the user and returns the raw value, which is not recoverable afterwards.
    Task<string> IssueAsync(Guid userId, CancellationToken cancellationToken = default);
}
