using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class AddPartnerRooms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "access_days",
                table: "guest_invitations",
                type: "integer",
                nullable: false,
                defaultValue: 90);

            migrationBuilder.AddColumn<Guid>(
                name: "host_user_id",
                table: "conversations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_partner_room",
                table: "conversations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "access_expires_at_utc",
                table: "conversation_participants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_conversation_participants_is_guest_status",
                table: "conversation_participants",
                columns: new[] { "is_guest", "status" });

            // Phase 76: guests keep the end date they had, now per room, and every channel that has
            // a guest or an open guest invitation becomes a partner room. Its host is the
            // longest-standing manager, if it has one. The same SQL runs on both providers.
            migrationBuilder.Sql("""
                UPDATE conversation_participants SET access_expires_at_utc = (
                    SELECT g.access_expires_at_utc FROM organization_guests g
                    JOIN conversations c ON c.organization_id = g.organization_id
                    WHERE c.id = conversation_participants.conversation_id AND g.user_id = conversation_participants.user_id)
                WHERE is_guest;
                """);
            migrationBuilder.Sql("""
                UPDATE conversations SET is_partner_room = TRUE, visibility = 'Private', host_user_id = (
                    SELECT p.user_id FROM conversation_participants p
                    WHERE p.conversation_id = conversations.id AND p.status = 'Active' AND NOT p.is_guest AND p.role IN ('Administrator', 'Owner')
                    ORDER BY p.joined_at_utc, p.id LIMIT 1)
                WHERE type = 'Channel' AND (
                    EXISTS (SELECT 1 FROM conversation_participants p WHERE p.conversation_id = conversations.id AND p.is_guest AND p.status = 'Active')
                    OR EXISTS (SELECT 1 FROM guest_invitations i WHERE i.conversation_id = conversations.id AND i.status = 'Pending'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_conversation_participants_is_guest_status",
                table: "conversation_participants");

            migrationBuilder.DropColumn(
                name: "access_days",
                table: "guest_invitations");

            migrationBuilder.DropColumn(
                name: "host_user_id",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "is_partner_room",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "access_expires_at_utc",
                table: "conversation_participants");
        }
    }
}
