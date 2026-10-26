using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Abstractions;
using Cronotune.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Persistence;

public class TrackRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static Track NewTrack(string spotifyId, long? deezerId = 3135556, string title = "Bohemian Rhapsody", int releaseYear = 1975) => new()
    {
        SpotifyId = spotifyId,
        DeezerId = deezerId,
        Title = title,
        Artist = "Queen",
        ReleaseYear = releaseYear,
        YearSource = YearSource.Deezer,
        YearVerified = true,
        DurationMs = 354_000,
        MatchConfidence = 0.97f,
    };

    [Fact]
    public async Task Upsert_OfANewSpotifyId_InsertsTheTrack()
    {
        var stored = await UsingRepositoryAsync(tracks => tracks.UpsertAsync(NewTrack("upsert-new")));

        Assert.NotEqual(Guid.Empty, stored.Id);
        await using var context = database.CreateDbContext();
        var row = await context.Tracks.SingleAsync(t => t.SpotifyId == "upsert-new");
        Assert.Equal(stored.Id, row.Id);
        Assert.Equal(("Bohemian Rhapsody", 1975, 3135556L), (row.Title, row.ReleaseYear, row.DeezerId));
    }

    [Fact]
    public async Task Upsert_OfAKnownSpotifyId_UpdatesTheSameRowAndKeepsItsId()
    {
        var first = await UsingRepositoryAsync(tracks => tracks.UpsertAsync(NewTrack("upsert-twice")));

        var reseeded = new Track
        {
            SpotifyId = "upsert-twice",
            DeezerId = 999,
            Title = "Bohemian Rhapsody (Remastered 2011)",
            Artist = "Queen & Friends",
            ReleaseYear = 1974,
            YearSource = YearSource.Spotify,
            YearVerified = false,
            DurationMs = 355_000,
            MatchConfidence = 0.5f,
        };
        var second = await UsingRepositoryAsync(tracks => tracks.UpsertAsync(reseeded));

        Assert.Equal(first.Id, second.Id);
        await using var context = database.CreateDbContext();
        var row = await context.Tracks.SingleAsync(t => t.SpotifyId == "upsert-twice");
        Assert.Equal(first.Id, row.Id);
        Assert.Equal(999L, row.DeezerId);
        Assert.Equal("Bohemian Rhapsody (Remastered 2011)", row.Title);
        Assert.Equal("Queen & Friends", row.Artist);
        Assert.Equal(1974, row.ReleaseYear);
        Assert.Equal(YearSource.Spotify, row.YearSource);
        Assert.False(row.YearVerified);
        Assert.Equal(355_000, row.DurationMs);
        Assert.Equal(0.5f, row.MatchConfidence);
    }

    [Fact]
    public async Task Upsert_RepeatedWithIdenticalData_AdvancesUpdatedAtAndKeepsCreatedAt()
    {
        var track = await UsingRepositoryAsync(tracks => tracks.UpsertAsync(NewTrack("upsert-stamp")));
        var (createdAt, firstUpdatedAt) = await ReadTimestampsAsync(track.Id);

        await UsingRepositoryAsync(tracks => tracks.UpsertAsync(NewTrack("upsert-stamp")));

        var (createdAtAfter, updatedAt) = await ReadTimestampsAsync(track.Id);
        Assert.Equal(createdAt, createdAtAfter);
        Assert.True(updatedAt > firstUpdatedAt, $"updated_at should advance: {firstUpdatedAt:O} -> {updatedAt:O}");
    }

    [Fact]
    public async Task GetBySpotifyId_ReturnsTheStoredTrack_OrNull()
    {
        var stored = await UsingRepositoryAsync(tracks => tracks.UpsertAsync(NewTrack("by-spotify-id")));

        var found = await UsingRepositoryAsync(tracks => tracks.GetBySpotifyIdAsync("by-spotify-id"));
        var missing = await UsingRepositoryAsync(tracks => tracks.GetBySpotifyIdAsync("no-such-track"));

        Assert.Equal(stored.Id, found?.Id);
        Assert.Null(missing);
    }

    [Fact]
    public async Task GetByDeezerId_ReturnsEveryTrackHoldingThatId()
    {
        await UsingRepositoryAsync(tracks => tracks.UpsertAsync(NewTrack("deezer-single", deezerId: 4242)));
        await UsingRepositoryAsync(tracks => tracks.UpsertAsync(NewTrack("deezer-album", deezerId: 4242)));
        await UsingRepositoryAsync(tracks => tracks.UpsertAsync(NewTrack("deezer-other", deezerId: 4343)));

        var found = await UsingRepositoryAsync(tracks => tracks.GetByDeezerIdAsync(4242));

        Assert.Equal(["deezer-album", "deezer-single"], found.Select(t => t.SpotifyId).Order());
    }

    [Fact]
    public async Task GetByDeezerId_OfAnUnknownId_ReturnsNothing()
    {
        var found = await UsingRepositoryAsync(tracks => tracks.GetByDeezerIdAsync(-1));

        Assert.Empty(found);
    }

    // A fresh scope per call, as a request or a seeder command would have.
    private async Task<T> UsingRepositoryAsync<T>(Func<ITrackRepository, Task<T>> action)
    {
        await using var services = database.CreateServices();
        await using var scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ITrackRepository>());
    }

    private async Task<(DateTime CreatedAt, DateTime UpdatedAt)> ReadTimestampsAsync(Guid trackId)
    {
        await using var context = database.CreateDbContext();
        var createdAt = await context.Database
            .SqlQuery<DateTime>($"SELECT created_at AS \"Value\" FROM tracks WHERE id = {trackId}").SingleAsync();
        var updatedAt = await context.Database
            .SqlQuery<DateTime>($"SELECT updated_at AS \"Value\" FROM tracks WHERE id = {trackId}").SingleAsync();
        return (createdAt, updatedAt);
    }
}
