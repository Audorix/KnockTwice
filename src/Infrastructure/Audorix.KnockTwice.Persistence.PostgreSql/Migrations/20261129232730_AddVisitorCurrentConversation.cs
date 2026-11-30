using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class AddVisitorCurrentConversation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "current_conversation_id",
                table: "visitors",
                type: "uuid",
                nullable: true);
            // Existing visitors keep chatting in their latest website conversation of the widget.
            migrationBuilder.Sql("""
                UPDATE visitors SET current_conversation_id = (
                    SELECT c.id FROM conversations c
                    JOIN conversation_participants p ON p.conversation_id = c.id
                    WHERE c.widget_id = visitors.widget_id AND c.type = 'Website' AND p.user_id = visitors.user_id AND p.status = 'Active'
                    ORDER BY c.created_at_utc DESC, c.id DESC
                    LIMIT 1);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "current_conversation_id",
                table: "visitors");
        }
    }
}
