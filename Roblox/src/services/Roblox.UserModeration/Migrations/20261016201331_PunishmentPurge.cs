using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.UserModeration.Migrations
{
    /// <inheritdoc />
    public partial class PunishmentPurge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PurgedAt",
                table: "Punishments",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PurgedAt",
                table: "Punishments");
        }
    }
}
