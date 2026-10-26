using Cronotune.Domain.Rules;
using Cronotune.Domain.Tests.TestData;

namespace Cronotune.Domain.Tests.Rules;

public class WinConditionTests
{
    [Theory]
    [InlineData(9, 10, false)]
    [InlineData(10, 10, true)]
    [InlineData(11, 10, true)]
    [InlineData(4, 5, false)] // target_cards is configurable per session (spec.md §4.3)
    [InlineData(5, 5, true)]
    public void HasWon_IsTrueOnlyAtOrAboveTheTargetCardCount(int cardCount, int targetCards, bool expected)
    {
        var player = Players.WithCards(cardCount);

        Assert.Equal(expected, WinCondition.HasWon(player, targetCards));
    }

    [Fact]
    public void HasWon_AppliesToADisconnectedPlayerToo()
    {
        // spec.md §2.4/§7.6: a disconnected player's timed-out placement counts as a normal attempt,
        // so a lucky auto-place can still win the game.
        var player = Players.WithCards(10);
        player.IsConnected = false;

        Assert.True(WinCondition.HasWon(player, targetCards: 10));
    }
}
