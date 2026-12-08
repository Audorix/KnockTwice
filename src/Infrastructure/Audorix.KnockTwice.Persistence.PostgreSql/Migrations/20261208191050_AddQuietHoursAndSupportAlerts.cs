using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class AddQuietHoursAndSupportAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing people get 22:00-07:00 (off) and support assignment alerts on, like new ones.
            migrationBuilder.AddColumn<bool>(
                name: "quiet_hours_enabled",
                table: "user_profiles",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "quiet_hours_end",
                table: "user_profiles",
                type: "integer",
                nullable: false,
                defaultValue: 420);

            migrationBuilder.AddColumn<int>(
                name: "quiet_hours_start",
                table: "user_profiles",
                type: "integer",
                nullable: false,
                defaultValue: 1320);

            migrationBuilder.AddColumn<string>(
                name: "quiet_hours_time_zone",
                table: "user_profiles",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "support_assignment_alerts",
                table: "user_profiles",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "quiet_hours_enabled",
                table: "user_profiles");

            migrationBuilder.DropColumn(
                name: "quiet_hours_end",
                table: "user_profiles");

            migrationBuilder.DropColumn(
                name: "quiet_hours_start",
                table: "user_profiles");

            migrationBuilder.DropColumn(
                name: "quiet_hours_time_zone",
                table: "user_profiles");

            migrationBuilder.DropColumn(
                name: "support_assignment_alerts",
                table: "user_profiles");
        }
    }
}
