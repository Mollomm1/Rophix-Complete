using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Notifications.Migrations
{
    /// <inheritdoc />
    public partial class GameUpdates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GameUpdateInteractions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GameUpdateId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(450)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameUpdateInteractions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GameUpdates",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UniverseId = table.Column<long>(type: "bigint", nullable: false),
                    RootPlaceId = table.Column<long>(type: "bigint", nullable: false),
                    UniverseName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Content = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatorType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatorId = table.Column<long>(type: "bigint", nullable: false),
                    CreatorName = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameUpdates", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GameUpdateInteractions_GameUpdateId_UserId_Type",
                table: "GameUpdateInteractions",
                columns: new[] { "GameUpdateId", "UserId", "Type" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GameUpdates_UniverseId_CreatedOn",
                table: "GameUpdates",
                columns: new[] { "UniverseId", "CreatedOn" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GameUpdateInteractions");

            migrationBuilder.DropTable(
                name: "GameUpdates");
        }
    }
}
