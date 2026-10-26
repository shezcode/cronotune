using Cronotune.Domain.Entities;

namespace Cronotune.Domain.Tests.TestData;

internal static class Players
{
    public static GamePlayer Seated(int turnOrder, bool isConnected = true) =>
        new(userId: null, guestId: Guid.NewGuid())
        {
            DisplayName = $"Player {turnOrder}",
            TurnOrder = turnOrder,
            IsConnected = isConnected,
        };

    public static GamePlayer WithCards(int cardCount, int turnOrder = 0)
    {
        var player = Seated(turnOrder);
        for (var i = 0; i < cardCount; i++)
        {
            player.Timeline.AddCard(Tracks.FromYear(1960 + i));
        }

        return player;
    }

    public static GamePlayer WithTokens(int tokens)
    {
        var player = Seated(turnOrder: 0);
        for (var i = 0; i < tokens; i++)
        {
            player.AwardToken();
        }

        return player;
    }
}
