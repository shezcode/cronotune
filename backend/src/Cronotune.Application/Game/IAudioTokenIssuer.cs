namespace Cronotune.Application.Game;

// Fetches a preview and issues its opaque credential. A missing preview leaves the turn playable without audio.
public interface IAudioTokenIssuer
{
    Task<Guid?> IssueAsync(long? deezerId, Guid roundId, Guid sessionId, CancellationToken cancellationToken = default);

    // Starts fetching a preview a later turn is likely to need and returns at once. Never throws, and never holds
    // the caller's room lock: a failed prefetch only makes that turn's issuance fetch for itself.
    void Prefetch(long? deezerId);
}
