namespace Cronotune.Domain.ValueObjects;

public sealed record YearInterval
{
    public int? LowerBound { get; }

    public int? UpperBound { get; }

    public YearInterval(int? lowerBound, int? upperBound)
    {
        if (lowerBound > upperBound)
        {
            throw new ArgumentException(
                $"Lower bound {lowerBound} cannot be greater than upper bound {upperBound}.",
                nameof(lowerBound));
        }

        LowerBound = lowerBound;
        UpperBound = upperBound;
    }

    public bool Contains(int year) =>
        (LowerBound is null || LowerBound <= year) && (UpperBound is null || year <= UpperBound);
}
