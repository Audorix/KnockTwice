using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class Phase90SupportTranslation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "reads_support_untranslated",
                table: "user_profiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "original_body",
                table: "deleted_messages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "translated_to",
                table: "deleted_messages",
                type: "TEXT",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "customer_language",
                table: "conversations",
                type: "TEXT",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "original_body",
                table: "conversation_events",
                type: "TEXT",
                maxLength: 20000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "translated_to",
                table: "conversation_events",
                type: "TEXT",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "support_cases",
                table: "ai_settings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "reads_support_untranslated",
                table: "user_profiles");

            migrationBuilder.DropColumn(
                name: "original_body",
                table: "deleted_messages");

            migrationBuilder.DropColumn(
                name: "translated_to",
                table: "deleted_messages");

            migrationBuilder.DropColumn(
                name: "customer_language",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "original_body",
                table: "conversation_events");

            migrationBuilder.DropColumn(
                name: "translated_to",
                table: "conversation_events");

            migrationBuilder.DropColumn(
                name: "support_cases",
                table: "ai_settings");
        }
    }
}
