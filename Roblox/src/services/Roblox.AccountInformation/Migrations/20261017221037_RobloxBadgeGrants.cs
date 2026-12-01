using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.AccountInformation.Migrations
{
    /// <inheritdoc />
    public partial class RobloxBadgeGrants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RobloxBadgeGrants",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    BadgeId = table.Column<int>(type: "int", nullable: false),
                    Granted = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RobloxBadgeGrants", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RobloxBadgeGrants_UserId_BadgeId",
                table: "RobloxBadgeGrants",
                columns: new[] { "UserId", "BadgeId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RobloxBadgeGrants");
        }
    }
}
