using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Users.Migrations
{
    /// <inheritdoc />
    public partial class AddDiscordIdIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Users_DiscordId",
                table: "Users",
                column: "DiscordId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_DiscordId",
                table: "Users");
        }
    }
}
