using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cronotune.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGameAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "game_players",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    guest_id = table.Column<Guid>(type: "uuid", nullable: true),
                    display_name = table.Column<string>(type: "text", nullable: false),
                    turn_order = table.Column<int>(type: "integer", nullable: false),
                    tokens = table.Column<int>(type: "integer", nullable: false),
                    is_connected = table.Column<bool>(type: "boolean", nullable: false),
                    joined_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_game_players", x => x.id);
                    table.CheckConstraint("ck_game_players_exactly_one_identity", "(user_id IS NULL) <> (guest_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_game_players_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "game_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_code = table.Column<string>(type: "char(6)", nullable: false),
                    deck_id = table.Column<Guid>(type: "uuid", nullable: false),
                    host_player_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    target_cards = table.Column<int>(type: "integer", nullable: false, defaultValue: 10),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_game_sessions", x => x.id);
                    table.CheckConstraint("ck_game_sessions_target_cards_positive", "target_cards > 0");
                    table.ForeignKey(
                        name: "fk_game_sessions_decks_deck_id",
                        column: x => x.deck_id,
                        principalTable: "decks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_game_sessions_game_players_host_player_id",
                        column: x => x.host_player_id,
                        principalTable: "game_players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "game_results",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    final_rank = table.Column<int>(type: "integer", nullable: false),
                    cards_at_end = table.Column<int>(type: "integer", nullable: false),
                    won = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_game_results", x => x.id);
                    table.ForeignKey(
                        name: "fk_game_results_game_players_player_id",
                        column: x => x.player_id,
                        principalTable: "game_players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_game_results_game_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "game_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_game_players_session_id_turn_order",
                table: "game_players",
                columns: new[] { "session_id", "turn_order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_game_players_user_id",
                table: "game_players",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_game_results_player_id",
                table: "game_results",
                column: "player_id");

            migrationBuilder.CreateIndex(
                name: "ix_game_results_session_id_player_id",
                table: "game_results",
                columns: new[] { "session_id", "player_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_game_sessions_deck_id",
                table: "game_sessions",
                column: "deck_id");

            migrationBuilder.CreateIndex(
                name: "ix_game_sessions_host_player_id",
                table: "game_sessions",
                column: "host_player_id");

            migrationBuilder.CreateIndex(
                name: "ix_game_sessions_room_code",
                table: "game_sessions",
                column: "room_code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_game_players_game_sessions_session_id",
                table: "game_players",
                column: "session_id",
                principalTable: "game_sessions",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_game_players_game_sessions_session_id",
                table: "game_players");

            migrationBuilder.DropTable(
                name: "game_results");

            migrationBuilder.DropTable(
                name: "game_sessions");

            migrationBuilder.DropTable(
                name: "game_players");
        }
    }
}
