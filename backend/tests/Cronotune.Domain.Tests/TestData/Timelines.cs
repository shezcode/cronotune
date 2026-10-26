using Cronotune.Domain.Entities;

namespace Cronotune.Domain.Tests.TestData;

internal static class Timelines
{
    public static Timeline WithYears(params int[] releaseYears)
    {
        var timeline = new Timeline();
        foreach (var year in releaseYears)
        {
            timeline.AddCard(Tracks.FromYear(year));
        }

        return timeline;
    }
}
