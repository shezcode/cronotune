using Cronotune.Domain.Entities;
using Cronotune.Domain.Tests.TestData;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Domain.Tests.Entities;

public class TimelineTests
{
    [Fact]
    public void NewTimeline_HasNoCards()
    {
        var timeline = new Timeline();

        Assert.Empty(timeline.Cards);
    }

    [Fact]
    public void AddCard_KeepsCardsSortedByReleaseYear()
    {
        var timeline = new Timeline();

        timeline.AddCard(Tracks.FromYear(1992));
        timeline.AddCard(Tracks.FromYear(1975));
        timeline.AddCard(Tracks.FromYear(2001));

        Assert.Equal([1975, 1992, 2001], timeline.Cards.Select(card => card.ReleaseYear));
    }

    [Fact]
    public void Cards_CannotBeModifiedBypassingAddCard()
    {
        var timeline = new Timeline();
        timeline.AddCard(Tracks.FromYear(1992));

        var cardsAsList = (IList<Track>)timeline.Cards;

        Assert.Throws<NotSupportedException>(() => cardsAsList.Insert(0, Tracks.FromYear(2020)));
    }

    [Fact]
    public void PlacementIntervals_ForAnEmptyTimeline_IsASingleUnboundedInterval()
    {
        var timeline = new Timeline();

        Assert.Equal([new YearInterval(null, null)], timeline.PlacementIntervals());
    }

    [Fact]
    public void PlacementIntervals_OffersOneIntervalPerGapIncludingBothEdges()
    {
        var timeline = new Timeline();
        timeline.AddCard(Tracks.FromYear(2001));
        timeline.AddCard(Tracks.FromYear(1985));
        timeline.AddCard(Tracks.FromYear(1992));

        Assert.Equal(
            [
                new YearInterval(null, 1985),
                new YearInterval(1985, 1992),
                new YearInterval(1992, 2001),
                new YearInterval(2001, null),
            ],
            timeline.PlacementIntervals());
    }

    [Fact]
    public void PlacementIntervals_WithTwoCardsFromTheSameYear_OffersAZeroWidthGapBetweenThem()
    {
        var timeline = new Timeline();
        timeline.AddCard(Tracks.FromYear(1985));
        timeline.AddCard(Tracks.FromYear(1985));

        Assert.Equal(
            [
                new YearInterval(null, 1985),
                new YearInterval(1985, 1985),
                new YearInterval(1985, null),
            ],
            timeline.PlacementIntervals());
    }
}
