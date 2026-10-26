using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cronotune.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCatalogue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "decks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    region = table.Column<string>(type: "text", nullable: false),
                    source_playlist_id = table.Column<string>(type: "text", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_decks", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tracks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    spotify_id = table.Column<string>(type: "text", nullable: false),
                    deezer_id = table.Column<long>(type: "bigint", nullable: true),
                    title = table.Column<string>(type: "text", nullable: false),
                    artist = table.Column<string>(type: "text", nullable: false),
                    release_year = table.Column<int>(type: "integer", nullable: false),
                    year_source = table.Column<string>(type: "text", nullable: false),
                    year_verified = table.Column<bool>(type: "boolean", nullable: false),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    match_confidence = table.Column<float>(type: "real", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tracks", x => x.id);
                    table.CheckConstraint("ck_tracks_match_confidence_range", "match_confidence >= 0 AND match_confidence <= 1");
                });

            migrationBuilder.CreateTable(
                name: "deck_tracks",
                columns: table => new
                {
                    deck_id = table.Column<Guid>(type: "uuid", nullable: false),
                    track_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deck_tracks", x => new { x.deck_id, x.track_id });
                    table.ForeignKey(
                        name: "fk_deck_tracks_decks_deck_id",
                        column: x => x.deck_id,
                        principalTable: "decks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_deck_tracks_tracks_track_id",
                        column: x => x.track_id,
                        principalTable: "tracks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_deck_tracks_track_id",
                table: "deck_tracks",
                column: "track_id");

            migrationBuilder.CreateIndex(
                name: "ix_tracks_deezer_id",
                table: "tracks",
                column: "deezer_id");

            migrationBuilder.CreateIndex(
                name: "ix_tracks_spotify_id",
                table: "tracks",
                column: "spotify_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tracks_unverified_year",
                table: "tracks",
                column: "year_verified",
                filter: "year_verified = false");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "deck_tracks");

            migrationBuilder.DropTable(
                name: "decks");

            migrationBuilder.DropTable(
                name: "tracks");
        }
    }
}
