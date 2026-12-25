using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddConversationExports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "conversation_exports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    conversation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    user_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    from_ticks = table.Column<long>(type: "INTEGER", nullable: true),
                    to_ticks = table.Column<long>(type: "INTEGER", nullable: true),
                    up_to_sequence = table.Column<long>(type: "INTEGER", nullable: false),
                    include_files = table.Column<bool>(type: "INTEGER", nullable: false),
                    time_zone = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    language = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    status = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    storage_key = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    storage_provider = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    size = table.Column<long>(type: "INTEGER", nullable: false),
                    message_count = table.Column<int>(type: "INTEGER", nullable: false),
                    file_count = table.Column<int>(type: "INTEGER", nullable: false),
                    skipped_file_count = table.Column<int>(type: "INTEGER", nullable: false),
                    attempts = table.Column<int>(type: "INTEGER", nullable: false),
                    available_ticks = table.Column<long>(type: "INTEGER", nullable: false),
                    lease_token = table.Column<Guid>(type: "TEXT", nullable: true),
                    requested_ticks = table.Column<long>(type: "INTEGER", nullable: false),
                    kept_from_ticks = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conversation_exports", x => x.id);
                    table.ForeignKey(
                        name: "fk_conversation_exports_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_conversation_exports_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_conversation_exports_conversation_id",
                table: "conversation_exports",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "ix_conversation_exports_kept_from_ticks",
                table: "conversation_exports",
                column: "kept_from_ticks");

            migrationBuilder.CreateIndex(
                name: "ix_conversation_exports_status_available_ticks",
                table: "conversation_exports",
                columns: new[] { "status", "available_ticks" });

            migrationBuilder.CreateIndex(
                name: "ix_conversation_exports_user_id_requested_ticks",
                table: "conversation_exports",
                columns: new[] { "user_id", "requested_ticks" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "conversation_exports");
        }
    }
}
