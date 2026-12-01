using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Economy.Migrations
{
    /// <inheritdoc />
    public partial class StarCodeAffiliates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StarCodeAffiliates",
                columns: table => new
                {
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    StarCodeId = table.Column<long>(type: "bigint", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StarCodeAffiliates", x => x.UserId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StarCodeAffiliates_StarCodeId",
                table: "StarCodeAffiliates",
                column: "StarCodeId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StarCodeAffiliates");
        }
    }
}
