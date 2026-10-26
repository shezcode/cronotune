using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cronotune.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OneOpenGamePerRoomCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_game_sessions_room_code",
                table: "game_sessions");

            migrationBuilder.CreateIndex(
                name: "ix_game_sessions_room_code",
                table: "game_sessions",
                column: "room_code",
                unique: true,
                filter: "status IN ('Lobby', 'InProgress')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_game_sessions_room_code",
                table: "game_sessions");

            migrationBuilder.CreateIndex(
                name: "ix_game_sessions_room_code",
                table: "game_sessions",
                column: "room_code",
                unique: true);
        }
    }
}
