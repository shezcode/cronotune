using Cronotune.Domain.Entities;

namespace Cronotune.Domain.Tests.Entities;

public class DeckTests
{
    [Theory]
    [InlineData(20, 20, true)]
    [InlineData(19, 20, true)]    // exactly 95%
    [InlineData(18, 20, false)]
    [InlineData(293, 308, true)]  // 95.1% of spec.md §8.3's 308-track deck
    [InlineData(292, 308, false)] // 94.8%: would wrongly pass if the percentage were rounded
    public void MeetsActivationThreshold_RequiresAtLeast95PercentVerified(
        int verifiedCount, int totalCount, bool expected)
    {
        Assert.Equal(expected, Deck.MeetsActivationThreshold(verifiedCount, totalCount));
    }

    [Fact]
    public void MeetsActivationThreshold_ForAnEmptyDeck_IsFalse()
    {
        // A deck with no tracks has nothing to deal, so it must never be offered to players.
        Assert.False(Deck.MeetsActivationThreshold(verifiedCount: 0, totalCount: 0));
    }
}
