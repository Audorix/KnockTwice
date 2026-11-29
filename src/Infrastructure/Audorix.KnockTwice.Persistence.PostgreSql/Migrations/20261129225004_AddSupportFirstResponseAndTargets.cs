using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class AddSupportFirstResponseAndTargets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "support_target_high_minutes",
                table: "organizations",
                type: "integer",
                nullable: false,
                defaultValue: 60);

            migrationBuilder.AddColumn<int>(
                name: "support_target_low_minutes",
                table: "organizations",
                type: "integer",
                nullable: false,
                defaultValue: 1440);

            migrationBuilder.AddColumn<int>(
                name: "support_target_normal_minutes",
                table: "organizations",
                type: "integer",
                nullable: false,
                defaultValue: 240);

            migrationBuilder.AddColumn<int>(
                name: "support_target_urgent_minutes",
                table: "organizations",
                type: "integer",
                nullable: false,
                defaultValue: 15);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "first_response_at_utc",
                table: "conversations",
                type: "timestamp with time zone",
                nullable: true);
            // Existing cases: the team's first reply is the first message from someone other than the visitor.
            migrationBuilder.Sql("""
                UPDATE conversations SET first_response_at_utc = (
                    SELECT MIN(e.created_at_utc) FROM conversation_events e
                    WHERE e.conversation_id = conversations.id AND e.kind = 'Message' AND e.actor_user_id <> conversations.created_by_user_id)
                WHERE type = 'Website';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "support_target_high_minutes",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "support_target_low_minutes",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "support_target_normal_minutes",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "support_target_urgent_minutes",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "first_response_at_utc",
                table: "conversations");
        }
    }
}
