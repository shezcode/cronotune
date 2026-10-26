using Cronotune.Domain.Rules;
using Cronotune.Domain.Tests.TestData;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Domain.Tests.Rules;

public class PlacementValidatorTests
{
    [Theory]
    [InlineData(1950)]
    [InlineData(2024)]
    public void Validate_OnAnEmptyTimeline_UnboundedClaimIsCorrectForAnyYear(int actualYear)
    {
        var outcome = PlacementValidator.Validate(
            Timelines.WithYears(), new YearInterval(null, null), actualYear);

        Assert.Equal(PlacementOutcome.Correct, outcome);
    }

    [Theory]
    [InlineData(1988, PlacementOutcome.Correct)]
    [InlineData(1970, PlacementOutcome.Incorrect)]
    [InlineData(2010, PlacementOutcome.Incorrect)]
    public void Validate_BetweenTwoCards_IsCorrectOnlyInsideTheirYears(int actualYear, PlacementOutcome expected)
    {
        var timeline = Timelines.WithYears(1985, 1992, 2001);

        var outcome = PlacementValidator.Validate(timeline, new YearInterval(1985, 1992), actualYear);

        Assert.Equal(expected, outcome);
    }

    [Theory]
    [InlineData(1970, PlacementOutcome.Correct)]
    [InlineData(1985, PlacementOutcome.Correct)] // tie with the earliest card
    [InlineData(1990, PlacementOutcome.Incorrect)]
    public void Validate_BeforeTheEarliestCard_IsCorrectOnlyAtOrBeforeItsYear(int actualYear, PlacementOutcome expected)
    {
        var timeline = Timelines.WithYears(1985, 1992, 2001);

        var outcome = PlacementValidator.Validate(timeline, new YearInterval(null, 1985), actualYear);

        Assert.Equal(expected, outcome);
    }

    [Theory]
    [InlineData(2015, PlacementOutcome.Correct)]
    [InlineData(2001, PlacementOutcome.Correct)] // tie with the latest card
    [InlineData(1990, PlacementOutcome.Incorrect)]
    public void Validate_AfterTheLatestCard_IsCorrectOnlyAtOrAfterItsYear(int actualYear, PlacementOutcome expected)
    {
        var timeline = Timelines.WithYears(1985, 1992, 2001);

        var outcome = PlacementValidator.Validate(timeline, new YearInterval(2001, null), actualYear);

        Assert.Equal(expected, outcome);
    }

    [Fact]
    public void Validate_WhenTheTrackTiesANeighbouringCard_IsCorrectOnEitherSideOfThatCard()
    {
        // spec.md §2.2 [DECIDED]: a year equal to an adjacent card's year counts as correct on either side.
        var timeline = Timelines.WithYears(1985, 1992, 2001);

        var beforeTheTiedCard = PlacementValidator.Validate(timeline, new YearInterval(1985, 1992), actualYear: 1992);
        var afterTheTiedCard = PlacementValidator.Validate(timeline, new YearInterval(1992, 2001), actualYear: 1992);

        Assert.Equal(PlacementOutcome.Correct, beforeTheTiedCard);
        Assert.Equal(PlacementOutcome.Correct, afterTheTiedCard);
    }

    [Theory]
    [InlineData(null, null)] // "anywhere" is only legal on an empty timeline
    [InlineData(1980, 2000)] // spans a card
    [InlineData(1985, 2001)] // skips over the 1992 card
    [InlineData(1986, 1991)] // bounds that aren't any card's year
    [InlineData(null, 1992)] // open-ended, but skips over the 1985 card
    [InlineData(1985, null)] // open-ended, but skips over the 1992 and 2001 cards
    public void Validate_WithAClaimThatIsNotAGapInTheTimeline_IsIllegalEvenIfItContainsTheYear(
        int? lowerBound, int? upperBound)
    {
        var timeline = Timelines.WithYears(1985, 1992, 2001);

        var outcome = PlacementValidator.Validate(timeline, new YearInterval(lowerBound, upperBound), actualYear: 1990);

        Assert.Equal(PlacementOutcome.Illegal, outcome);
    }

    [Fact]
    public void Validate_OnAnEmptyTimeline_ABoundedClaimIsIllegal()
    {
        var outcome = PlacementValidator.Validate(
            Timelines.WithYears(), new YearInterval(1980, 2000), actualYear: 1990);

        Assert.Equal(PlacementOutcome.Illegal, outcome);
    }
}
