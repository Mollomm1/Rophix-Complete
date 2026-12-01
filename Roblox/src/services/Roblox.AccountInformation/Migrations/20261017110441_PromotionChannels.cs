using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.AccountInformation.Migrations
{
    /// <inheritdoc />
    public partial class PromotionChannels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Facebook",
                table: "AccountInfos",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PromotionChannelsVisibility",
                table: "AccountInfos",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Twitch",
                table: "AccountInfos",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Twitter",
                table: "AccountInfos",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Youtube",
                table: "AccountInfos",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Facebook",
                table: "AccountInfos");

            migrationBuilder.DropColumn(
                name: "PromotionChannelsVisibility",
                table: "AccountInfos");

            migrationBuilder.DropColumn(
                name: "Twitch",
                table: "AccountInfos");

            migrationBuilder.DropColumn(
                name: "Twitter",
                table: "AccountInfos");

            migrationBuilder.DropColumn(
                name: "Youtube",
                table: "AccountInfos");
        }
    }
}
