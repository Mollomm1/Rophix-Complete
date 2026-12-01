using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Games.Migrations
{
    /// <inheritdoc />
    public partial class GamePasses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DeveloperProducts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UniverseId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IconImageAssetId = table.Column<long>(type: "bigint", nullable: false),
                    PriceInRobux = table.Column<long>(type: "bigint", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Updated = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeveloperProducts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GamePasses",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false),
                    UniverseId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IconImageAssetId = table.Column<long>(type: "bigint", nullable: false),
                    Price = table.Column<long>(type: "bigint", nullable: false),
                    IsForSale = table.Column<bool>(type: "bit", nullable: false),
                    Sales = table.Column<long>(type: "bigint", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Updated = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GamePasses", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeveloperProducts_UniverseId_Name",
                table: "DeveloperProducts",
                columns: new[] { "UniverseId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GamePasses_UniverseId",
                table: "GamePasses",
                column: "UniverseId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeveloperProducts");

            migrationBuilder.DropTable(
                name: "GamePasses");
        }
    }
}
