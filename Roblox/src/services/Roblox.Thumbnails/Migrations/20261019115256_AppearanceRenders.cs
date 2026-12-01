using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Thumbnails.Migrations
{
    /// <inheritdoc />
    public partial class AppearanceRenders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AppearanceRenders",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Size = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Png = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppearanceRenders", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppearanceRenders_Hash_Kind_Size",
                table: "AppearanceRenders",
                columns: new[] { "Hash", "Kind", "Size" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppearanceRenders");
        }
    }
}
