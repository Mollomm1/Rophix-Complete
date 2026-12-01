using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Games.Migrations
{
    /// <inheritdoc />
    public partial class AvatarSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AnimationType",
                table: "Universes",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "PlayerChoice");

            migrationBuilder.AddColumn<string>(
                name: "AvatarOverrides",
                table: "Universes",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "AvatarScales",
                table: "Universes",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CollisionType",
                table: "Universes",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "OuterBox");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AnimationType",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "AvatarOverrides",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "AvatarScales",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "CollisionType",
                table: "Universes");
        }
    }
}
