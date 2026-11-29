using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class AddCaseNumbersAndBusinessHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "business_hours",
                table: "widgets",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "time_zone",
                table: "widgets",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "UTC");

            migrationBuilder.AddColumn<long>(
                name: "support_case_counter",
                table: "organizations",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "case_number",
                table: "conversations",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reply_email",
                table: "conversations",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            // Existing website conversations get case numbers per organization in creation order
            // (version 7 ids sort by time), and each organization's counter continues after them.
            migrationBuilder.Sql("""
                UPDATE conversations SET case_number = (
                    SELECT COUNT(*) FROM conversations c2
                    WHERE c2.organization_id = conversations.organization_id AND c2.type = 'Website' AND c2.id <= conversations.id)
                WHERE type = 'Website' AND organization_id IS NOT NULL;
                """);
            migrationBuilder.Sql("""
                UPDATE organizations SET support_case_counter = (
                    SELECT COUNT(*) FROM conversations c WHERE c.organization_id = organizations.id AND c.type = 'Website');
                """);

            migrationBuilder.CreateIndex(
                name: "ux_conversations_case_number",
                table: "conversations",
                columns: new[] { "organization_id", "case_number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_conversations_case_number",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "business_hours",
                table: "widgets");

            migrationBuilder.DropColumn(
                name: "time_zone",
                table: "widgets");

            migrationBuilder.DropColumn(
                name: "support_case_counter",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "case_number",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "reply_email",
                table: "conversations");
        }
    }
}
