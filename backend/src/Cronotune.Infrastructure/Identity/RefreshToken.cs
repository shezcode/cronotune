namespace Cronotune.Infrastructure.Identity;

// Only hashes are stored; revoked rows remain available for reuse detection until the login family expires.
public class RefreshToken
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public Guid FamilyId { get; init; }

    public DateTime SessionStartedAt { get; init; }

    public required string TokenHash { get; init; }

    public DateTime ExpiresAt { get; init; }

    public DateTime? RevokedAt { get; set; }
}
