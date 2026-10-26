namespace Cronotune.Application.Game;

public enum DeadlineAction
{
    None,
    BeginTurn,
    AutoSubmit,
    RemoveLobby,
    EvictOver,
}

// Time decisions only; the coordinator applies them after checking again under the room's lock.
public static class DeadlineDecision
{
    public static readonly TimeSpan ReconnectGraceWindow = TimeSpan.FromMinutes(2);

    public static readonly TimeSpan PauseTimeout = TimeSpan.FromMinutes(30);

    public static readonly TimeSpan LobbyIdleTimeout = TimeSpan.FromMinutes(30);

    // Long enough for a refreshed results page or "Back to lobby"; after it, a game that is over leaves memory.
    public static readonly TimeSpan EndedRoomTimeout = TimeSpan.FromMinutes(30);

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
            GamePhase.Ended or GamePhase.Abandoned when now - lastActivityAt >= EndedRoomTimeout =>
                DeadlineAction.EvictOver,
            _ => DeadlineAction.None,
        };
}
