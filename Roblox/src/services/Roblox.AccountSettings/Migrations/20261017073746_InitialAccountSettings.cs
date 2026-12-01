using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.AccountSettings.Migrations
{
    /// <inheritdoc />
    public partial class InitialAccountSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Blocks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    BlockedUserId = table.Column<long>(type: "bigint", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Blocks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Settings",
                columns: table => new
                {
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    AppChatPrivacy = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    GameChatPrivacy = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    PrivateMessagePrivacy = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    InventoryPrivacy = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    TradePrivacy = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    TradeValue = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Theme = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Updated = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Settings", x => x.UserId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Blocks_BlockedUserId",
                table: "Blocks",
                column: "BlockedUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Blocks_UserId_BlockedUserId",
                table: "Blocks",
                columns: new[] { "UserId", "BlockedUserId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Blocks");

            migrationBuilder.DropTable(
                name: "Settings");
        }
    }
}
