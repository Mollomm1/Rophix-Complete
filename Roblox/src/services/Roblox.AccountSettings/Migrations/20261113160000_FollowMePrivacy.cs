using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.AccountSettings.Migrations
{
    /// <inheritdoc />
    public partial class FollowMePrivacy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FollowMePrivacy",
                table: "Settings",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Friends");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FollowMePrivacy",
                table: "Settings");
        }
    }
}
