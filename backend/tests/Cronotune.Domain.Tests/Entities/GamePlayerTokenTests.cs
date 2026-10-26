using Cronotune.Domain.Tests.TestData;

namespace Cronotune.Domain.Tests.Entities;

public class GamePlayerTokenTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    [InlineData(5, 3)] // spec.md §2.3: at most 3 tokens held; extra awards are a no-op, not an error
    public void AwardToken_AddsOneTokenUpToTheMaximumOfThree(int awards, int expectedTokens)
    {
        var player = Players.Seated(turnOrder: 0);

        for (var i = 0; i < awards; i++)
        {
            player.AwardToken();
        }

        Assert.Equal(expectedTokens, player.Tokens);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(3, false)] // already at the cap: nothing is added, and the caller needs to know
    public void AwardToken_ReportsWhetherATokenWasActuallyAdded(int startingTokens, bool expected)
    {
        var player = Players.WithTokens(startingTokens);

        Assert.Equal(expected, player.AwardToken());
    }

    [Fact]
    public void TrySpendTokenToSkip_WithATokenAndNoSkipYet_SpendsExactlyOne()
    {
        var player = Players.WithTokens(2);

        var skipped = player.TrySpendTokenToSkip(alreadySkippedThisTurn: false);

        Assert.True(skipped);
        Assert.Equal(1, player.Tokens);
    }

    [Fact]
    public void TrySpendTokenToSkip_WithNoTokens_IsRefused()
    {
        var player = Players.WithTokens(0);

        var skipped = player.TrySpendTokenToSkip(alreadySkippedThisTurn: false);

        Assert.False(skipped);
        Assert.Equal(0, player.Tokens);
    }

    [Fact]
    public void TrySpendTokenToSkip_ASecondTimeInTheSameTurn_IsRefusedEvenWithTokensLeft()
    {
        // spec.md §2.3 [DECIDED]: at most one skip per turn, even if the player holds more tokens.
        var player = Players.WithTokens(2);

        var skipped = player.TrySpendTokenToSkip(alreadySkippedThisTurn: true);

        Assert.False(skipped);
        Assert.Equal(2, player.Tokens);
    }
}
