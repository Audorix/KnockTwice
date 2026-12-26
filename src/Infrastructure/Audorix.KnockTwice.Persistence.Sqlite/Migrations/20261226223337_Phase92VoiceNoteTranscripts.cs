using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class Phase92VoiceNoteTranscripts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "voice_notes",
                table: "ai_settings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "attachment_id",
                table: "ai_jobs",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "attachment_transcripts",
                columns: table => new
                {
                    attachment_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    conversation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    message_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    text = table.Column<string>(type: "TEXT", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attachment_transcripts", x => x.attachment_id);
                    table.ForeignKey(
                        name: "fk_attachment_transcripts_attachments_attachment_id",
                        column: x => x.attachment_id,
                        principalTable: "attachments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ai_jobs_attachment_id",
                table: "ai_jobs",
                column: "attachment_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_attachment_transcripts_message_id",
                table: "attachment_transcripts",
                column: "message_id");

            migrationBuilder.AddForeignKey(
                name: "fk_ai_jobs_attachments_attachment_id",
                table: "ai_jobs",
                column: "attachment_id",
                principalTable: "attachments",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_ai_jobs_attachments_attachment_id",
                table: "ai_jobs");

            migrationBuilder.DropTable(
                name: "attachment_transcripts");

            migrationBuilder.DropIndex(
                name: "ix_ai_jobs_attachment_id",
                table: "ai_jobs");

            migrationBuilder.DropColumn(
                name: "voice_notes",
                table: "ai_settings");

            migrationBuilder.DropColumn(
                name: "attachment_id",
                table: "ai_jobs");
        }
    }
}
