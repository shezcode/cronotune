using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cronotune.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class KeyUnverifiedQueueOnPageOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_tracks_unverified_year",
                table: "tracks");

            migrationBuilder.CreateIndex(
                name: "ix_tracks_unverified_year",
                table: "tracks",
                columns: new[] { "created_at", "id" },
                filter: "year_verified = false");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_tracks_unverified_year",
                table: "tracks");

            migrationBuilder.CreateIndex(
                name: "ix_tracks_unverified_year",
                table: "tracks",
                column: "year_verified",
                filter: "year_verified = false");
        }
    }
}
