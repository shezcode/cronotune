using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Cronotune.Api.Tests.Persistence;

// Asserts the database shape spec.md §4.1 fixes, since other tools (psql, the admin queue, the seeder) rely on it.
public class CatalogueSchemaTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task Tracks_HaveAnIndexOnDeezerId()
    {
        var definitions = await IndexDefinitionsAsync("tracks");

        Assert.Contains(definitions, definition => definition.Contains("(deezer_id)") && !definition.Contains("WHERE"));
    }

    [Fact]
    public async Task Tracks_HaveAPartialIndexForTheUnverifiedYearQueue_KeyedOnItsPageOrder()
    {
        var definitions = await IndexDefinitionsAsync("tracks");

        // Keyed on the queue's ORDER BY: year_verified is constant inside the filter, so keying on it would not help.
        Assert.Contains(definitions, definition =>
            definition.Contains("(created_at, id)") && definition.Contains("WHERE (year_verified = false)"));
    }

    [Theory]
    [InlineData("tracks", "year_source")]
    [InlineData("decks", "region")]
    public async Task EnumColumns_AreStoredAsText(string table, string column)
    {
        await using var context = database.CreateDbContext();

        var dataType = await context.Database.SqlQuery<string>(
            $"SELECT data_type AS \"Value\" FROM information_schema.columns WHERE table_name = {table} AND column_name = {column}")
            .SingleAsync();

        // Text, not an integer: adding an enum member later must never renumber existing rows.
        Assert.Equal("text", dataType);
    }

    [Fact]
    public async Task EnumValues_AreWrittenAsTheirNames()
    {
        await using (var context = database.CreateDbContext())
        {
            context.Tracks.Add(new Track
            {
                SpotifyId = "enum-names",
                Title = "Macarena",
                Artist = "Los del Río",
                ReleaseYear = 1993,
                YearSource = YearSource.Manual,
            });
            context.Decks.Add(new Deck { Name = "Enum names", Region = Region.ES, SourcePlaylistId = "pl-enum" });
            await context.SaveChangesAsync();
        }

        await using (var context = database.CreateDbContext())
        {
            var yearSource = await context.Database
                .SqlQuery<string>($"SELECT year_source AS \"Value\" FROM tracks WHERE spotify_id = 'enum-names'").SingleAsync();
            var region = await context.Database
                .SqlQuery<string>($"SELECT region AS \"Value\" FROM decks WHERE source_playlist_id = 'pl-enum'").SingleAsync();

            Assert.Equal("Manual", yearSource);
            Assert.Equal("ES", region);
        }
    }

    private async Task<List<string>> IndexDefinitionsAsync(string table)
    {
        await using var context = database.CreateDbContext();
        return await context.Database
            .SqlQuery<string>($"SELECT indexdef AS \"Value\" FROM pg_indexes WHERE tablename = {table}")
            .ToListAsync();
    }
}
