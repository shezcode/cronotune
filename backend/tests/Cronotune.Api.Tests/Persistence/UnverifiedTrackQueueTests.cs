using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Abstractions;
using Cronotune.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Persistence;

// Its own fixture: the queue reads every unverified track in the database, so no other test may add any.
public class UnverifiedTrackQueueTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task GetUnverified_PagesThroughOnlyUnverifiedTracks_OldestFirst()
    {
        string[] spotifyIds = ["q1", "verified-a", "q2", "q3", "verified-b", "q4", "q5"];
        foreach (var spotifyId in spotifyIds)
        {
            await UsingRepositoryAsync(tracks => tracks.UpsertAsync(new Track
            {
                SpotifyId = spotifyId,
                Title = spotifyId,
                Artist = "Various",
                ReleaseYear = 2004,
                YearSource = YearSource.Deezer,
                YearVerified = spotifyId.StartsWith("verified"),
            }));
        }

        // Re-seeding an old track must not move it to the back of the queue.
        await UsingRepositoryAsync(tracks => tracks.UpsertAsync(new Track
        {
            SpotifyId = "q1", Title = "q1", Artist = "Various", ReleaseYear = 1975, YearSource = YearSource.Manual,
        }));

        var pages = new List<IReadOnlyList<Track>>();
        for (var offset = 0; offset < 6; offset += 2)
        {
            pages.Add(await UsingRepositoryAsync(tracks => tracks.GetUnverifiedAsync(offset, limit: 2)));
        }

        Assert.Equal(
            [["q1", "q2"], ["q3", "q4"], ["q5"]],
            pages.Select(page => page.Select(t => t.SpotifyId).ToArray()));
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(0, 0)]
    [InlineData(0, -5)]
    public async Task GetUnverified_WithAnInvalidPage_Throws(int offset, int limit)
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => UsingRepositoryAsync(tracks => tracks.GetUnverifiedAsync(offset, limit)));
    }

    private async Task<T> UsingRepositoryAsync<T>(Func<ITrackRepository, Task<T>> action)
    {
        await using var services = database.CreateServices();
        await using var scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ITrackRepository>());
    }
}
