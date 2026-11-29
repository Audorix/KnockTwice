using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class AddSupportAgentAvailability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "support_availability",
                table: "organization_members",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                // Existing members start Offline (nobody receives conversations without opting in).
                defaultValue: "Offline");

            migrationBuilder.AddColumn<int>(
                name: "support_capacity",
                table: "organization_members",
                type: "integer",
                nullable: false,
                defaultValue: 5); // OrganizationMember.DefaultSupportCapacity
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "support_availability",
                table: "organization_members");

            migrationBuilder.DropColumn(
                name: "support_capacity",
                table: "organization_members");
        }
    }
}
