using Cronotune.Domain.Rules;

namespace Cronotune.Application.Game;

// The turn loop (spec.md §7.3): BetweenTurns → BeginTurn → AwaitingPlacement → EndTurn → BetweenTurns, or Ended
// once the active player reaches the target or the draw pile runs out. Each transition sets the one PhaseDeadline the scanner watches (§7.5).
// A transition from the wrong phase throws: every caller holds the room's lock and must check the phase first, so
// a wrong one is a bug, not a race. Call under the room's lock.
public sealed class RoundStateMachine(TimeProvider time)
{
    // spec.md §2.4 and §7.3: the pause before every turn, the first one included.
    public static readonly TimeSpan BetweenTurnsPause = TimeSpan.FromSeconds(5);

    // CONTEXT.md "Empty game" and "Resume": the least a turn gets back when its clock starts again.
    public static readonly TimeSpan ShortestTurnTimeLeft = TimeSpan.FromSeconds(10);

    // Gives the turn to the next seat, draws its track and starts the room's Turn duration. The track stays on the
    // session and never goes into an event (spec.md §7.2).
    public TurnStarted BeginTurn(GameSession session)
    {
        RequirePhase(session, GamePhase.BetweenTurns);
        var drawPile = session.DrawPile ?? throw new InvalidOperationException("A started game has a draw pile.");
        var players = session.Players;
        var next = session.ActivePlayerId is { } activeId
            ? TurnSequencer.Next(
                session.FindSeat(activeId)?.TurnOrder ?? session.LastActiveTurnOrder
                    ?? throw new InvalidOperationException("The last active player has no turn order."),
                players)
            : players.MinBy(player => player.TurnOrder)!;

        var deadline = time.GetUtcNow() + session.TurnDuration;
        session.CurrentTrack = drawPile.Draw();
        session.PlacementLocked = false;
        session.HasSkippedThisTurn = false;
        session.PendingPlacement = null;
        session.ActivePlayerId = next.Id;
        session.LastActiveTurnOrder = next.TurnOrder;
        session.RoundNumber++;
        session.RoundId = Guid.NewGuid();
        session.Phase = GamePhase.AwaitingPlacement;
        session.PhaseDeadline = deadline;
        return new TurnStarted(session.RoundId.Value, next.Id, session.RoundNumber, deadline);
    }

    // Ends the turn once its round has resolved. cardAwarded puts the turn's track on the active player's timeline;
    // otherwise it is discarded (spec.md §2.1). Only the active player can have gained a card, so only they are
    // checked for a win (WinCondition). Returns GameEnded on a win or an empty draw pile, and nothing otherwise.
    public IReadOnlyList<GameEvent> EndTurn(GameSession session, bool cardAwarded)
    {
        RequirePhase(session, GamePhase.AwaitingPlacement);
        var active = session.FindSeat(session.ActivePlayerId!.Value)
            ?? throw new InvalidOperationException("The active player has no seat.");
        active.RecordPlacement(cardAwarded);
        if (cardAwarded)
        {
            active.Timeline.AddCard(session.CurrentTrack!);
        }

        session.CurrentTrack = null;
        if (WinCondition.HasWon(active, session.TargetCards))
        {
            return EndGame(session, active.Id);
        }

        var exhausted = EndIfDeckExhausted(session);
        if (exhausted.Count > 0)
        {
            return exhausted;
        }

        session.Phase = GamePhase.BetweenTurns;
        session.PhaseDeadline = time.GetUtcNow() + BetweenTurnsPause;
        return [];
    }

    // Wrong placements and grace expiry both discard tracks; either can exhaust the pile.
    // Finish with the remaining seats' standings, with no winner when the leaders are tied.
    public IReadOnlyList<GameEvent> EndIfDeckExhausted(GameSession session)
    {
        if (session.DrawPile!.Count > 0)
        {
            return [];
        }
        var mostCards = session.Players.Max(player => player.Timeline.Cards.Count);
        var leaders = session.Players.Where(player => player.Timeline.Cards.Count == mostCards).ToList();
        return EndGame(session, leaders.Count == 1 ? leaders[0].Id : null);
    }

    private static IReadOnlyList<GameEvent> EndGame(GameSession session, Guid? winnerId)
    {
        session.Phase = GamePhase.Ended;
        session.PhaseDeadline = null;
        return [new GameEnded(winnerId, Standings(session, winnerId))];
    }

    // Competition ranking: equal card counts share a rank; the next rank skips the tied seats.
    // Turn order keeps ties deterministic. The first player to reach the target always ranks first.
    private static IReadOnlyList<PlayerStanding> Standings(GameSession session, Guid? winnerId)
    {
        var ordered = session.Players.OrderByDescending(player => player.Id == winnerId)
            .ThenByDescending(player => player.Timeline.Cards.Count).ThenBy(player => player.TurnOrder).ToList();
        List<PlayerStanding> standings = [];
        var rank = 1;
        for (var index = 0; index < ordered.Count; index++)
        {
            var player = ordered[index];
            if (index > 0 && (ordered[index - 1].Id == winnerId
                || player.Timeline.Cards.Count != ordered[index - 1].Timeline.Cards.Count))
            {
                rank = index + 1;
            }
            standings.Add(new PlayerStanding(player.Id, player.Timeline.Cards.Count, rank));
        }
        return standings;
    }

    private static void RequirePhase(GameSession session, GamePhase expected)
    {
        if (session.Phase != expected)
        {
            throw new InvalidOperationException(
                $"Room {session.RoomCode} is in {session.Phase}, not {expected}.");
        }
    }
}
