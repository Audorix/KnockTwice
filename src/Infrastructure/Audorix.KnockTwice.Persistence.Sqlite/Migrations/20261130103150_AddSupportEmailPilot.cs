using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddSupportEmailPilot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "inbound_email",
                table: "widgets",
                type: "TEXT",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "via_email",
                table: "visitors",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "email_subject",
                table: "conversations",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_email_message_id",
                table: "conversations",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "started_by_email",
                table: "conversations",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "support_email_outbox",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    conversation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    entry_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    due_at_ticks = table.Column<long>(type: "INTEGER", nullable: false),
                    attempts = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_support_email_outbox", x => x.id);
                    table.ForeignKey(
                        name: "fk_support_email_outbox_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_widgets_inbound_email",
                table: "widgets",
                column: "inbound_email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_visitors_widget_id_email",
                table: "visitors",
                columns: new[] { "widget_id", "email" });

            migrationBuilder.CreateIndex(
                name: "ix_support_email_outbox_conversation_id",
                table: "support_email_outbox",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "ix_support_email_outbox_due_at_ticks",
                table: "support_email_outbox",
                column: "due_at_ticks");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "support_email_outbox");

            migrationBuilder.DropIndex(
                name: "ix_widgets_inbound_email",
                table: "widgets");

            migrationBuilder.DropIndex(
                name: "ix_visitors_widget_id_email",
                table: "visitors");

            migrationBuilder.DropColumn(
                name: "inbound_email",
                table: "widgets");

            migrationBuilder.DropColumn(
                name: "via_email",
                table: "visitors");

            migrationBuilder.DropColumn(
                name: "email_subject",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "last_email_message_id",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "started_by_email",
                table: "conversations");
        }
    }
}
