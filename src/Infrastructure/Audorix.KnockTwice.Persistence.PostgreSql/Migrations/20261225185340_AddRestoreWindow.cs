using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class AddRestoreWindow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_attachments_linked_ready",
                table: "attachments");

            migrationBuilder.CreateTable(
                name: "deleted_messages",
                columns: table => new
                {
                    entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_ticks = table.Column<long>(type: "bigint", nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    mentions = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deleted_messages", x => x.entry_id);
                    table.ForeignKey(
                        name: "fk_deleted_messages_conversation_events_conversation_id_entry_~",
                        columns: x => new { x.conversation_id, x.entry_id },
                        principalTable: "conversation_events",
                        principalColumns: new[] { "conversation_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_deleted_messages_users_deleted_by_user_id",
                        column: x => x.deleted_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_attachments_linked_ready",
                table: "attachments",
                sql: "message_entry_id IS NULL OR status IN ('Ready', 'Deleted', 'Retained')");

            migrationBuilder.CreateIndex(
                name: "ix_deleted_messages_conversation_id_entry_id",
                table: "deleted_messages",
                columns: new[] { "conversation_id", "entry_id" });

            migrationBuilder.CreateIndex(
                name: "ix_deleted_messages_deleted_by_user_id",
                table: "deleted_messages",
                column: "deleted_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_deleted_messages_person",
                table: "deleted_messages",
                columns: new[] { "conversation_id", "deleted_by_user_id", "deleted_ticks" });

            migrationBuilder.CreateIndex(
                name: "ix_deleted_messages_ticks",
                table: "deleted_messages",
                column: "deleted_ticks");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "deleted_messages");

            migrationBuilder.DropCheckConstraint(
                name: "ck_attachments_linked_ready",
                table: "attachments");

            migrationBuilder.AddCheckConstraint(
                name: "ck_attachments_linked_ready",
                table: "attachments",
                sql: "message_entry_id IS NULL OR status IN ('Ready', 'Deleted')");
        }
    }
}
