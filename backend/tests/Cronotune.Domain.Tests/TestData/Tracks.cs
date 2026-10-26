using Cronotune.Domain.Entities;

namespace Cronotune.Domain.Tests.TestData;

internal static class Tracks
{
    public static Track FromYear(int releaseYear) => new()
    {
        Id = Guid.NewGuid(),
        SpotifyId = Guid.NewGuid().ToString("N"),
        Title = $"Track from {releaseYear}",
        Artist = "Test Artist",
        ReleaseYear = releaseYear,
        YearSource = YearSource.Deezer,
        DeezerId = Random.Shared.NextInt64(1, long.MaxValue),
    };
}
