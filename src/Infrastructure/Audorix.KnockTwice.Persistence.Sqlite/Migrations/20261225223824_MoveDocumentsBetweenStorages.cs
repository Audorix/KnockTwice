using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class MoveDocumentsBetweenStorages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "organization_file_moves",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    target = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    started_by_user_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    state = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    files = table.Column<long>(type: "INTEGER", nullable: false),
                    bytes = table.Column<long>(type: "INTEGER", nullable: false),
                    moved_files = table.Column<long>(type: "INTEGER", nullable: false),
                    moved_bytes = table.Column<long>(type: "INTEGER", nullable: false),
                    skipped = table.Column<int>(type: "INTEGER", nullable: false),
                    failures = table.Column<int>(type: "INTEGER", nullable: false),
                    error_code = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    started_at_ticks = table.Column<long>(type: "INTEGER", nullable: false),
                    finished_at_ticks = table.Column<long>(type: "INTEGER", nullable: true),
                    not_before_ticks = table.Column<long>(type: "INTEGER", nullable: false),
                    lease_token = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organization_file_moves", x => x.organization_id);
                    table.ForeignKey(
                        name: "fk_organization_file_moves_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stored_file_removals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    storage_provider = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    storage_key = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    not_before_ticks = table.Column<long>(type: "INTEGER", nullable: false),
                    attempts = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stored_file_removals", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stored_file_removals_not_before_ticks",
                table: "stored_file_removals",
                column: "not_before_ticks");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "organization_file_moves");

            migrationBuilder.DropTable(
                name: "stored_file_removals");
        }
    }
}
