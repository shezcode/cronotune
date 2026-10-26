namespace Cronotune.Infrastructure.Identity;

// spec.md §3.2 / §4.2 refresh_tokens: only a hash of the token is stored, and rows are revoked rather than deleted.
public class RefreshToken
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public required string TokenHash { get; init; }

    public DateTime ExpiresAt { get; init; }

    public DateTime? RevokedAt { get; set; }
}
