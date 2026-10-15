namespace Hitster.Application.Game;

public enum DeadlineAction
{
    None,
    BeginTurn,
    AutoSubmit,
    RemoveLobby,
}

// Time decisions only; the coordinator applies them after checking again under the room's lock.
public static class DeadlineDecision
{
    public static readonly TimeSpan ReconnectGraceWindow = TimeSpan.FromMinutes(2);

    public static readonly TimeSpan LobbyIdleTimeout = TimeSpan.FromMinutes(30);

    public static readonly TimeSpan UnattachedSeatTimeout = TimeSpan.FromSeconds(60);

    public static bool UnattachedSeatExpired(DateTimeOffset seatedAt, DateTimeOffset now) =>
        now - seatedAt > UnattachedSeatTimeout;

    public static DeadlineAction Evaluate(
        GamePhase phase, DateTimeOffset? phaseDeadline, DateTimeOffset lastActivityAt, DateTimeOffset now) =>
        phase switch
        {
            GamePhase.BetweenTurns when phaseDeadline <= now => DeadlineAction.BeginTurn,
            GamePhase.AwaitingPlacement when phaseDeadline <= now => DeadlineAction.AutoSubmit,
            GamePhase.Lobby when now - lastActivityAt >= LobbyIdleTimeout => DeadlineAction.RemoveLobby,
            _ => DeadlineAction.None,
        };
}
