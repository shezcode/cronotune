namespace Hitster.Application.Game;

// Resolves a preview and issues its opaque credential. A missing preview leaves the turn playable without audio.
public interface IAudioTokenIssuer
{
    Task<Guid?> IssueAsync(long? deezerId, Guid roundId, Guid sessionId, CancellationToken cancellationToken = default);
}
