using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.UserModeration.Migrations
{
    /// <inheritdoc />
    public partial class InitialUserModeration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Punishments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    OffensiveItem = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ModeratorNote = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ModeratorId = table.Column<long>(type: "bigint", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReactivatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PardonedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PardonedBy = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Punishments", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Punishments_UserId",
                table: "Punishments",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Punishments");
        }
    }
}
