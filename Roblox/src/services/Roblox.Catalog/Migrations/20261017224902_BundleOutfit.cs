using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Catalog.Migrations
{
    /// <inheritdoc />
    public partial class BundleOutfit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OutfitJson",
                table: "Bundles",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OutfitJson",
                table: "Bundles");
        }
    }
}
