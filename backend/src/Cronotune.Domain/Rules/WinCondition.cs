using Cronotune.Domain.Entities;

namespace Cronotune.Domain.Rules;

public static class WinCondition
{
    // spec.md §2.1's "first player to reach" the target is first in time, and with challenges deferred only
    // the active player can gain a card, so callers check the active player straight after each round
    // resolves rather than scanning all players.
    public static bool HasWon(GamePlayer player, int targetCards) => player.Timeline.Cards.Count >= targetCards;
}
