using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Economy.Migrations
{
    /// <inheritdoc />
    public partial class GiftCardFormat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Format",
                table: "GiftCards",
                type: "nvarchar(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "Legacy"); // the cards made before formats: XXXX-XXXX-XXXX
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Format",
                table: "GiftCards");
        }
    }
}
