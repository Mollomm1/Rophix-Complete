using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Groups.Migrations
{
    /// <inheritdoc />
    public partial class GroupsV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AreEnemiesAllowed",
                table: "Groups",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "AreGroupFundsVisible",
                table: "Groups",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "AreGroupGamesVisible",
                table: "Groups",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsLocked",
                table: "Groups",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ShoutCreated",
                table: "Groups",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ShoutPosterId",
                table: "Groups",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTime>(
                name: "ShoutUpdated",
                table: "Groups",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AreEnemiesAllowed",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "AreGroupFundsVisible",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "AreGroupGamesVisible",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "IsLocked",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "ShoutCreated",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "ShoutPosterId",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "ShoutUpdated",
                table: "Groups");
        }
    }
}
