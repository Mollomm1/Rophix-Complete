using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.AssetDelivery.Migrations
{
    /// <inheritdoc />
    public partial class LocalAssets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsLocal",
                table: "Assets",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsLocal",
                table: "Assets");
        }
    }
}
