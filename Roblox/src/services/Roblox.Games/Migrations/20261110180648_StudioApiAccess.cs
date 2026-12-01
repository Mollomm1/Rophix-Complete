using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Games.Migrations
{
    /// <inheritdoc />
    public partial class StudioApiAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "StudioApiAccess",
                table: "Universes",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StudioApiAccess",
                table: "Universes");
        }
    }
}
