using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.AssetDelivery.Migrations
{
    /// <inheritdoc />
    public partial class AssetModeration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ModeratedAt",
                table: "Assets",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ModeratedBy",
                table: "Assets",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModerationNote",
                table: "Assets",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ModerationStatus",
                table: "Assets",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ModeratedAt",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "ModeratedBy",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "ModerationNote",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "ModerationStatus",
                table: "Assets");
        }
    }
}
