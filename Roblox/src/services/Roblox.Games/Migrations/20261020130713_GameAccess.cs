using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Games.Migrations
{
    /// <inheritdoc />
    public partial class GameAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowPrivateServers",
                table: "Universes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsForSale",
                table: "Universes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsFriendsOnly",
                table: "Universes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "PaidProductId",
                table: "Universes",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "Price",
                table: "Universes",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "PrivateServerPrice",
                table: "Universes",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "AccessOwners",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UniverseId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccessOwners", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrivateServerMembers",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ServerId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivateServerMembers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrivateServers",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UniverseId = table.Column<long>(type: "bigint", nullable: false),
                    OwnerId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    JoinCode = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    SubscriptionActive = table.Column<bool>(type: "bit", nullable: false),
                    Price = table.Column<long>(type: "bigint", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancelReason = table.Column<int>(type: "int", nullable: false),
                    FriendsAllowed = table.Column<bool>(type: "bit", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Updated = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivateServers", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccessOwners_UniverseId_UserId",
                table: "AccessOwners",
                columns: new[] { "UniverseId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrivateServerMembers_ServerId_UserId",
                table: "PrivateServerMembers",
                columns: new[] { "ServerId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrivateServerMembers_UserId",
                table: "PrivateServerMembers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivateServers_JoinCode",
                table: "PrivateServers",
                column: "JoinCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrivateServers_UniverseId_OwnerId",
                table: "PrivateServers",
                columns: new[] { "UniverseId", "OwnerId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccessOwners");

            migrationBuilder.DropTable(
                name: "PrivateServerMembers");

            migrationBuilder.DropTable(
                name: "PrivateServers");

            migrationBuilder.DropColumn(
                name: "AllowPrivateServers",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "IsForSale",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "IsFriendsOnly",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "PaidProductId",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "Price",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "PrivateServerPrice",
                table: "Universes");
        }
    }
}
