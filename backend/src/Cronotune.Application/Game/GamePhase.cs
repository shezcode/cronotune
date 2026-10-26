namespace Cronotune.Application.Game;

// The phases a live session stores (spec.md §7.3 DECIDED). TurnStarted and RoundResolved are events, and resolution
// runs to completion under the session lock, so there is no stored Resolving phase.
public enum GamePhase
{
    Lobby,
    BetweenTurns,
    AwaitingPlacement,
    Ended,
    Abandoned,
}
