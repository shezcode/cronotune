using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Domain.Rules;

public static class PlacementValidator
{
    public static PlacementOutcome Validate(Timeline timeline, YearInterval claimedInterval, int actualYear)
    {
        // The client submits bounds, not a position (spec.md §4.4), so first confirm they describe a real
        // gap between two adjacent cards or an edge. Otherwise "anywhere" would always be correct.
        if (!timeline.PlacementIntervals().Contains(claimedInterval))
        {
            return PlacementOutcome.Illegal;
        }

        return claimedInterval.Contains(actualYear) ? PlacementOutcome.Correct : PlacementOutcome.Incorrect;
    }
}
