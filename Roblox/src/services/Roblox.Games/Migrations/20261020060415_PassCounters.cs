using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Games.Migrations
{
    /// <inheritdoc />
    public partial class PassCounters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // pass ids become an identity counter, sql server can't add identity to a column, so the table is rebuilt (rows re-added by hand)
            migrationBuilder.DropTable(name: "GamePasses");

            migrationBuilder.CreateTable(
                name: "Passes",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "16000000, 1"),
                    ProductId = table.Column<long>(type: "bigint", nullable: false),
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
                    table.PrimaryKey("PK_Passes", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Passes_UniverseId",
                table: "Passes",
                column: "UniverseId");

            migrationBuilder.AddColumn<long>(
                name: "ProductId",
                table: "DeveloperProducts",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "PassOwners",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GamePassId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PassOwners", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Products",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1150000000, 1"),
                    Kind = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TargetId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Products", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Receipts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Receipt = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    RequestId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    ProductId = table.Column<long>(type: "bigint", nullable: false),
                    DeveloperProductId = table.Column<long>(type: "bigint", nullable: false),
                    UniverseId = table.Column<long>(type: "bigint", nullable: false),
                    PlaceId = table.Column<long>(type: "bigint", nullable: false),
                    Price = table.Column<long>(type: "bigint", nullable: false),
                    Completed = table.Column<bool>(type: "bit", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Receipts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeveloperProducts_ProductId",
                table: "DeveloperProducts",
                column: "ProductId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Passes_ProductId",
                table: "Passes",
                column: "ProductId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PassOwners_GamePassId_UserId",
                table: "PassOwners",
                columns: new[] { "GamePassId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PassOwners_UserId",
                table: "PassOwners",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_Receipt",
                table: "Receipts",
                column: "Receipt",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_UserId_RequestId",
                table: "Receipts",
                columns: new[] { "UserId", "RequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_UserId_UniverseId_Completed",
                table: "Receipts",
                columns: new[] { "UserId", "UniverseId", "Completed" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PassOwners");

            migrationBuilder.DropTable(
                name: "Products");

            migrationBuilder.DropTable(
                name: "Receipts");

            migrationBuilder.DropIndex(
                name: "IX_DeveloperProducts_ProductId",
                table: "DeveloperProducts");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Passes",
                table: "Passes");

            migrationBuilder.DropIndex(
                name: "IX_Passes_ProductId",
                table: "Passes");

            migrationBuilder.DropColumn(
                name: "ProductId",
                table: "DeveloperProducts");

            migrationBuilder.DropColumn(
                name: "ProductId",
                table: "Passes");

            migrationBuilder.RenameTable(
                name: "Passes",
                newName: "GamePasses");

            migrationBuilder.RenameIndex(
                name: "IX_Passes_UniverseId",
                table: "GamePasses",
                newName: "IX_GamePasses_UniverseId");

            migrationBuilder.AlterColumn<long>(
                name: "Id",
                table: "GamePasses",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint")
                .OldAnnotation("SqlServer:Identity", "16000000, 1");

            migrationBuilder.AddPrimaryKey(
                name: "PK_GamePasses",
                table: "GamePasses",
                column: "Id");
        }
    }
}
