using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Games.Migrations
{
    /// <inheritdoc />
    public partial class DataStores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DataStoreEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UniverseId = table.Column<long>(type: "bigint", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Scope = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Target = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Value = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: true),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Updated = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataStoreEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlayerBlobs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UniverseId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Data = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    Updated = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerBlobs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DataStoreEntries_UniverseId_Type_Name_Scope_Number",
                table: "DataStoreEntries",
                columns: new[] { "UniverseId", "Type", "Name", "Scope", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_DataStoreEntries_UniverseId_Type_Name_Scope_Target",
                table: "DataStoreEntries",
                columns: new[] { "UniverseId", "Type", "Name", "Scope", "Target" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlayerBlobs_UniverseId_UserId",
                table: "PlayerBlobs",
                columns: new[] { "UniverseId", "UserId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DataStoreEntries");

            migrationBuilder.DropTable(
                name: "PlayerBlobs");
        }
    }
}
