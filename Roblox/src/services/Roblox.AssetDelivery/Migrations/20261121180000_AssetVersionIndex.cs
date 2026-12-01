using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.AssetDelivery.Migrations
{
    /// <inheritdoc />
    public partial class AssetVersionIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // every lookup by asset (latest version, a given version) scanned the whole table
            migrationBuilder.CreateIndex(
                name: "IX_AssetVersions_AssetId_Version",
                table: "AssetVersions",
                columns: new[] { "AssetId", "Version" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AssetVersions_AssetId_Version",
                table: "AssetVersions");
        }
    }
}
