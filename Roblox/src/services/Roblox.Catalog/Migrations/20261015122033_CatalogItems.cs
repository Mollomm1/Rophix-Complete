using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Catalog.Migrations
{
    /// <inheritdoc />
    public partial class CatalogItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Items",
                columns: table => new
                {
                    AssetId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AssetTypeId = table.Column<int>(type: "int", nullable: false),
                    CreatorId = table.Column<long>(type: "bigint", nullable: false),
                    CreatorType = table.Column<int>(type: "int", nullable: false),
                    PriceRobux = table.Column<int>(type: "int", nullable: false),
                    IsForSale = table.Column<bool>(type: "bit", nullable: false),
                    IsLimited = table.Column<bool>(type: "bit", nullable: false),
                    IsLimitedUnique = table.Column<bool>(type: "bit", nullable: false),
                    Stock = table.Column<int>(type: "int", nullable: true),
                    Sales = table.Column<long>(type: "bigint", nullable: false),
                    Genres = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsFeatured = table.Column<bool>(type: "bit", nullable: false),
                    OffSaleDeadline = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Updated = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Items", x => x.AssetId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Items_AssetTypeId_IsForSale",
                table: "Items",
                columns: new[] { "AssetTypeId", "IsForSale" });

            migrationBuilder.CreateIndex(
                name: "IX_Items_Updated",
                table: "Items",
                column: "Updated");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Items");
        }
    }
}
