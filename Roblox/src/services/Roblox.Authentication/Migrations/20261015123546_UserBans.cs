using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Authentication.Migrations
{
    /// <inheritdoc />
    public partial class UserBans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BanReason",
                table: "Credentials",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsBanned",
                table: "Credentials",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BanReason",
                table: "Credentials");

            migrationBuilder.DropColumn(
                name: "IsBanned",
                table: "Credentials");
        }
    }
}
