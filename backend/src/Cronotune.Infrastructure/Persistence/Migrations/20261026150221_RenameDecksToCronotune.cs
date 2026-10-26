using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cronotune.Infrastructure.Persistence.Migrations
{
    // Data only: gives the committed decks the names seed-catalogue.sh now seeds them with, so a deployed catalogue
    // is renamed without re-running the seeder. Matched on the source playlist, which is unique and never renamed. A
    // database without these decks is untouched.
    /// <inheritdoc />
    public partial class RenameDecksToCronotune : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE decks SET name = renamed.name
                FROM (VALUES
                    ('33MIiYhwrNTl9jVNbNYY9f', 'Cronotune Español'),
                    ('3ObfObWIsusCeYMiIotxd1', 'Cronotune US'),
                    ('6ldZKU8ytXsj33whhAX335', 'Cronotune Platinum')
                ) AS renamed (source_playlist_id, name)
                WHERE decks.source_playlist_id = renamed.source_playlist_id;
                """);
        }

        // One-way: the earlier names are retired branding.
        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
