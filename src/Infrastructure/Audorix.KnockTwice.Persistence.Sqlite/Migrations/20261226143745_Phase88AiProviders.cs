using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class Phase88AiProviders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Copies of text that was edited or deleted since. Until now they stayed.
            migrationBuilder.Sql(
                """
                DELETE FROM message_translations WHERE NOT EXISTS (
                    SELECT 1 FROM conversation_events e WHERE e.id = message_translations.message_id AND e.body = message_translations.original_text);
                """);

            migrationBuilder.DropColumn(
                name: "original_text",
                table: "message_translations");

            migrationBuilder.CreateTable(
                name: "ai_settings",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    capability = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    source = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    provider = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    endpoint = table.Column<string>(type: "TEXT", maxLength: 501, nullable: true),
                    model = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    protected_key = table.Column<string>(type: "TEXT", nullable: true),
                    monthly_token_limit = table.Column<long>(type: "INTEGER", nullable: false),
                    error_code = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ai_settings", x => new { x.organization_id, x.capability });
                    table.ForeignKey(
                        name: "fk_ai_settings_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ai_usage",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    capability = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    month = table.Column<int>(type: "INTEGER", nullable: false),
                    input_tokens = table.Column<long>(type: "INTEGER", nullable: false),
                    output_tokens = table.Column<long>(type: "INTEGER", nullable: false),
                    reserved_tokens = table.Column<long>(type: "INTEGER", nullable: false),
                    requests = table.Column<long>(type: "INTEGER", nullable: false),
                    warned_percent = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ai_usage", x => new { x.organization_id, x.capability, x.month });
                    table.ForeignKey(
                        name: "fk_ai_usage_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ai_settings");

            migrationBuilder.DropTable(
                name: "ai_usage");

            migrationBuilder.AddColumn<string>(
                name: "original_text",
                table: "message_translations",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
        }
    }
}
