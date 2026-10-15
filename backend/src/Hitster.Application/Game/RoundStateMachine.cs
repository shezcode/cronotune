using Hitster.Domain.Rules;

namespace Hitster.Application.Game;

// The turn loop (spec.md §7.3): BetweenTurns → BeginTurn → AwaitingPlacement → EndTurn → BetweenTurns, or Ended
// once the active player reaches the target. Each transition sets the one PhaseDeadline the scanner watches (§7.5).
// A transition from the wrong phase throws: every caller holds the room's lock and must check the phase first, so
// a wrong one is a bug, not a race. Call under the room's lock.
public sealed class RoundStateMachine(TimeProvider time)
{
    // spec.md §2.4.
    public static readonly TimeSpan TurnDuration = TimeSpan.FromSeconds(45);

    // spec.md §2.4 and §7.3: the pause before every turn, the first one included.
    public static readonly TimeSpan BetweenTurnsPause = TimeSpan.FromSeconds(5);

    // Gives the turn to the next seat, draws its track and starts the 45 s. The track stays on the session and never
    // goes into an event (spec.md §7.2).
    public TurnStarted BeginTurn(GameSession session)
    {
        RequirePhase(session, GamePhase.BetweenTurns);
        var drawPile = session.DrawPile ?? throw new InvalidOperationException("A started game has a draw pile.");
        var players = session.Players;
        var next = session.ActivePlayerId is { } activeId
            ? TurnSequencer.Next(
                (session.FindSeat(activeId) ?? throw new InvalidOperationException("The last active player has no seat."))
                    .TurnOrder,
                players)
            : players.MinBy(player => player.TurnOrder)!;

        var deadline = time.GetUtcNow() + TurnDuration;
        session.CurrentTrack = drawPile.Draw();
        session.ActivePlayerId = next.Id;
        session.RoundNumber++;
        session.RoundId = Guid.NewGuid();
        session.Phase = GamePhase.AwaitingPlacement;
        session.PhaseDeadline = deadline;
        return new TurnStarted(session.RoundId.Value, next.Id, session.RoundNumber, deadline);
    }

    // Ends the turn once its round has resolved. cardAwarded puts the turn's track on the active player's timeline;
    // otherwise it is discarded (spec.md §2.1). Only the active player can have gained a card, so only they are
    // checked for a win (WinCondition). Returns GameEnded on a win, and nothing otherwise.
    public IReadOnlyList<GameEvent> EndTurn(GameSession session, bool cardAwarded)
    {
        RequirePhase(session, GamePhase.AwaitingPlacement);
        var active = session.FindSeat(session.ActivePlayerId!.Value)
            ?? throw new InvalidOperationException("The active player has no seat.");
        if (cardAwarded)
        {
            active.Timeline.AddCard(session.CurrentTrack!);
        }

        session.CurrentTrack = null;
        if (WinCondition.HasWon(active, session.TargetCards))
        {
            session.Phase = GamePhase.Ended;
            session.PhaseDeadline = null;
            return [new GameEnded(active.Id, Standings(session))];
        }

        session.Phase = GamePhase.BetweenTurns;
        session.PhaseDeadline = time.GetUtcNow() + BetweenTurnsPause;
        return [];
    }

    // Most cards first, then turn order. Ranks and the audit write are step 7.4's.
    private static IReadOnlyList<PlayerStanding> Standings(GameSession session) =>
    [
        .. session.Players
            .OrderByDescending(player => player.Timeline.Cards.Count)
            .ThenBy(player => player.TurnOrder)
            .Select(player => new PlayerStanding(player.Id, player.Timeline.Cards.Count)),
    ];

    private static void RequirePhase(GameSession session, GamePhase expected)
    {
        if (session.Phase != expected)
        {
            throw new InvalidOperationException(
                $"Room {session.RoomCode} is in {session.Phase}, not {expected}.");
        }
    }
}
