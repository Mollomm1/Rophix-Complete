using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Economy.Migrations
{
    /// <inheritdoc />
    public partial class StarCodeCredit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "StarCodeRobux",
                table: "Orders",
                newName: "StarCodeCents");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "StarCodeCents",
                table: "Orders",
                newName: "StarCodeRobux");
        }
    }
}
