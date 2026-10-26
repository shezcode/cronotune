using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Domain.Entities;
using Cronotune.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cronotune.Api.Tests.Persistence;

public class CatalogueMappingTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static Track NewTrack(string spotifyId) => new()
    {
        SpotifyId = spotifyId,
        DeezerId = 3135556,
        Title = "Bohemian Rhapsody",
        Artist = "Queen",
        ReleaseYear = 1975,
        YearSource = YearSource.Deezer,
        YearVerified = true,
        DurationMs = 354_000,
        MatchConfidence = 0.97f,
    };

    [Fact]
    public async Task TrackAndDeckLinkedThroughDeckTracks_RoundTripWithAllFields()
    {
        var track = NewTrack(spotifyId: "round-trip");
        var deck = new Deck { Name = "Cronotune Español", Region = Region.ES, SourcePlaylistId = "pl-1", IsActive = true };

        await using (var context = database.CreateDbContext())
        {
            context.Tracks.Add(track);
            context.Decks.Add(deck);
            context.DeckTracks.Add(new DeckTrack { DeckId = deck.Id, TrackId = track.Id });
            await context.SaveChangesAsync();
        }

        await using (var context = database.CreateDbContext())
        {
            var storedTrack = await context.Tracks.SingleAsync(t => t.Id == track.Id);
            Assert.Equal("round-trip", storedTrack.SpotifyId);
            Assert.Equal(3135556L, storedTrack.DeezerId);
            Assert.Equal("Bohemian Rhapsody", storedTrack.Title);
            Assert.Equal("Queen", storedTrack.Artist);
            Assert.Equal(1975, storedTrack.ReleaseYear);
            Assert.Equal(YearSource.Deezer, storedTrack.YearSource);
            Assert.True(storedTrack.YearVerified);
            Assert.Equal(354_000, storedTrack.DurationMs);
            Assert.Equal(0.97f, storedTrack.MatchConfidence);

            var storedDeck = await context.Decks.SingleAsync(d => d.Id == deck.Id);
            Assert.Equal("Cronotune Español", storedDeck.Name);
            Assert.Equal(Region.ES, storedDeck.Region);
            Assert.Equal("pl-1", storedDeck.SourcePlaylistId);
            Assert.True(storedDeck.IsActive);

            Assert.True(await context.DeckTracks.AnyAsync(dt => dt.DeckId == deck.Id && dt.TrackId == track.Id));
        }
    }

    [Fact]
    public async Task SpotifyId_IsUnique()
    {
        await using var context = database.CreateDbContext();
        context.Tracks.Add(NewTrack(spotifyId: "duplicate"));
        context.Tracks.Add(NewTrack(spotifyId: "duplicate"));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Track_RecordsCreatedAtOnInsertAndAdvancesUpdatedAtOnChange()
    {
        var track = NewTrack(spotifyId: "timestamps");
        await using (var context = database.CreateDbContext())
        {
            context.Tracks.Add(track);
            await context.SaveChangesAsync();
        }

        var (createdAt, firstUpdatedAt) = await ReadTimestampsAsync(track.Id);
        Assert.InRange(createdAt, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(createdAt, firstUpdatedAt);

        await using (var context = database.CreateDbContext())
        {
            var stored = await context.Tracks.SingleAsync(t => t.Id == track.Id);
            stored.ReleaseYear = 1976; // e.g. an admin year correction
            await context.SaveChangesAsync();
        }

        var (createdAtAfterUpdate, updatedAt) = await ReadTimestampsAsync(track.Id);
        Assert.Equal(createdAt, createdAtAfterUpdate);
        Assert.True(updatedAt > firstUpdatedAt, $"updated_at should advance: {firstUpdatedAt:O} -> {updatedAt:O}");
    }

    [Fact]
    public async Task UpdatingADetachedTrack_NeverRewritesCreatedAt()
    {
        var track = NewTrack(spotifyId: "detached-update");
        await using (var context = database.CreateDbContext())
        {
            context.Tracks.Add(track);
            await context.SaveChangesAsync();
        }

        var (createdAt, _) = await ReadTimestampsAsync(track.Id);

        // An admin endpoint may attach a track it didn't load, which marks every property modified.
        var detached = new Track
        {
            Id = track.Id,
            SpotifyId = track.SpotifyId,
            Title = track.Title,
            Artist = track.Artist,
            ReleaseYear = 1976,
            YearSource = YearSource.Manual,
        };
        await using (var context = database.CreateDbContext())
        {
            context.Tracks.Update(detached);
            await context.SaveChangesAsync();
        }

        var (createdAtAfterUpdate, _) = await ReadTimestampsAsync(track.Id);
        Assert.Equal(createdAt, createdAtAfterUpdate);
    }

    [Theory]
    [InlineData(-0.1f)]
    [InlineData(1.5f)]
    public async Task MatchConfidence_OutsideZeroToOne_IsRejected(float confidence)
    {
        var track = NewTrack(spotifyId: $"confidence-{confidence}");
        track.MatchConfidence = confidence;
        await using var context = database.CreateDbContext();
        context.Tracks.Add(track);

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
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
