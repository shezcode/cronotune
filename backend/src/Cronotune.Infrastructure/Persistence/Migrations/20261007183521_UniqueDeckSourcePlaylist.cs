using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cronotune.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UniqueDeckSourcePlaylist : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_decks_source_playlist_id",
                table: "decks",
                column: "source_playlist_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_decks_source_playlist_id",
                table: "decks");
        }
    }
}
