using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Games.Migrations
{
    /// <inheritdoc />
    public partial class AdTargetsAndSponsoredCampaigns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ModerationStatus",
                table: "UserAds",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<long>(
                name: "TargetId",
                table: "UserAds",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "TargetName",
                table: "UserAds",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "TargetType",
                table: "UserAds",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Ages",
                table: "SponsoredGames",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<long>(
                name: "DaySpentTenths",
                table: "SponsoredGames",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "Devices",
                table: "SponsoredGames",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Gender",
                table: "SponsoredGames",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Name",
                table: "SponsoredGames",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "Refunded",
                table: "SponsoredGames",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "SpendDay",
                table: "SponsoredGames",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<long>(
                name: "SpentTenths",
                table: "SponsoredGames",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "Stopped",
                table: "SponsoredGames",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "TotalBudget",
                table: "SponsoredGames",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ModerationStatus",
                table: "UserAds");

            migrationBuilder.DropColumn(
                name: "TargetId",
                table: "UserAds");

            migrationBuilder.DropColumn(
                name: "TargetName",
                table: "UserAds");

            migrationBuilder.DropColumn(
                name: "TargetType",
                table: "UserAds");

            migrationBuilder.DropColumn(
                name: "Ages",
                table: "SponsoredGames");

            migrationBuilder.DropColumn(
                name: "DaySpentTenths",
                table: "SponsoredGames");

            migrationBuilder.DropColumn(
                name: "Devices",
                table: "SponsoredGames");

            migrationBuilder.DropColumn(
                name: "Gender",
                table: "SponsoredGames");

            migrationBuilder.DropColumn(
                name: "Name",
                table: "SponsoredGames");

            migrationBuilder.DropColumn(
                name: "Refunded",
                table: "SponsoredGames");

            migrationBuilder.DropColumn(
                name: "SpendDay",
                table: "SponsoredGames");

            migrationBuilder.DropColumn(
                name: "SpentTenths",
                table: "SponsoredGames");

            migrationBuilder.DropColumn(
                name: "Stopped",
                table: "SponsoredGames");

            migrationBuilder.DropColumn(
                name: "TotalBudget",
                table: "SponsoredGames");
        }
    }
}
