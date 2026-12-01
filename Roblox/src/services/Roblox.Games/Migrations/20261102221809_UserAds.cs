using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Games.Migrations
{
    /// <inheritdoc />
    public partial class UserAds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SponsoredGames",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UniverseId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Bid = table.Column<long>(type: "bigint", nullable: false),
                    RunStart = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RunEnd = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Impressions = table.Column<long>(type: "bigint", nullable: false),
                    Clicks = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SponsoredGames", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UserAds",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatorId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Size = table.Column<int>(type: "int", nullable: false),
                    ImageAssetId = table.Column<long>(type: "bigint", nullable: false),
                    TargetUrl = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Bid = table.Column<long>(type: "bigint", nullable: false),
                    RunStart = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RunEnd = table.Column<DateTime>(type: "datetime2", nullable: true),
                    TotalBid = table.Column<long>(type: "bigint", nullable: false),
                    Impressions = table.Column<long>(type: "bigint", nullable: false),
                    Clicks = table.Column<long>(type: "bigint", nullable: false),
                    RunImpressions = table.Column<long>(type: "bigint", nullable: false),
                    RunClicks = table.Column<long>(type: "bigint", nullable: false),
                    Deleted = table.Column<bool>(type: "bit", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserAds", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SponsoredGames_RunEnd",
                table: "SponsoredGames",
                column: "RunEnd");

            migrationBuilder.CreateIndex(
                name: "IX_UserAds_Size_RunEnd",
                table: "UserAds",
                columns: new[] { "Size", "RunEnd" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SponsoredGames");

            migrationBuilder.DropTable(
                name: "UserAds");
        }
    }
}
