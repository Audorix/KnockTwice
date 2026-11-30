using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.PostgreSql.Migrations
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
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "via_email",
                table: "visitors",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "email_subject",
                table: "conversations",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_email_message_id",
                table: "conversations",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "started_by_email",
                table: "conversations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "support_email_outbox",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    due_at_ticks = table.Column<long>(type: "bigint", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false)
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
