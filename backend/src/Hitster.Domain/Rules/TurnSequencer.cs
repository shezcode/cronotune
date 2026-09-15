using Hitster.Domain.Entities;

namespace Hitster.Domain.Rules;

public static class TurnSequencer
{
    // Disconnected players are deliberately not skipped: spec.md §7.6 keeps their seat and lets their
    // turn resolve through the placement timeout. Removed players are simply absent from the list.
    public static GamePlayer Next(int currentTurnOrder, IReadOnlyList<GamePlayer> players)
    {
        var inTurnOrder = players.OrderBy(player => player.TurnOrder).ToList();

        return inTurnOrder.FirstOrDefault(player => player.TurnOrder > currentTurnOrder) ?? inTurnOrder[0];
    }

    // spec.md §7.6: the host role passes to the lowest turn_order connected player.
    public static GamePlayer? NextHost(IReadOnlyList<GamePlayer> players) =>
        players
            .Where(player => player.IsConnected)
            .OrderBy(player => player.TurnOrder)
            .FirstOrDefault();
}
