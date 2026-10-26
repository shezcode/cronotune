using Cronotune.Domain.ValueObjects;

namespace Cronotune.Domain.Tests.ValueObjects;

public class YearIntervalTests
{
    [Theory]
    [InlineData(1990, true)]
    [InlineData(1970, false)]
    [InlineData(2000, false)]
    public void Contains_WithBothBounds_IsTrueOnlyBetweenThem(int year, bool expected)
    {
        var interval = new YearInterval(1985, 1992);

        Assert.Equal(expected, interval.Contains(year));
    }

    [Theory]
    [InlineData(1900, true)]
    [InlineData(1990, false)]
    public void Contains_WithNullLowerBound_IsUnboundedBelow(int year, bool expected)
    {
        var interval = new YearInterval(null, 1985);

        Assert.Equal(expected, interval.Contains(year));
    }

    [Theory]
    [InlineData(2020, true)]
    [InlineData(1990, false)]
    public void Contains_WithNullUpperBound_IsUnboundedAbove(int year, bool expected)
    {
        var interval = new YearInterval(2001, null);

        Assert.Equal(expected, interval.Contains(year));
    }

    [Theory]
    [InlineData(1985)]
    [InlineData(1992)]
    public void Contains_OnExactBoundaryYear_IsTrue(int year)
    {
        // spec.md §2.2: a track tied with a neighbouring card's year is correct on either side.
        var interval = new YearInterval(1985, 1992);

        Assert.True(interval.Contains(year));
    }

    [Theory]
    [InlineData(1900)]
    [InlineData(2020)]
    public void Contains_WithBothBoundsNull_AcceptsAnyYear(int year)
    {
        var interval = new YearInterval(null, null);

        Assert.True(interval.Contains(year));
    }

    [Fact]
    public void TwoYearIntervalsWithTheSameBounds_AreEqual()
    {
        var first = new YearInterval(1985, null);
        var second = new YearInterval(1985, null);

        Assert.Equal(first, second);
        Assert.True(first == second);
    }

    [Fact]
    public void Constructor_WithLowerBoundAboveUpperBound_Throws()
    {
        Assert.Throws<ArgumentException>(() => new YearInterval(1992, 1985));
    }

    [Fact]
    public void Constructor_WithEqualBounds_IsAllowed()
    {
        // Two adjacent timeline cards can share a release year, so a zero-width interval is legitimate.
        var interval = new YearInterval(1985, 1985);

        Assert.True(interval.Contains(1985));
    }
}
