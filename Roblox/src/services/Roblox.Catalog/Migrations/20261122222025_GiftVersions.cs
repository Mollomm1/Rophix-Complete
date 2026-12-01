using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Catalog.Migrations
{
    /// <inheritdoc />
    public partial class GiftVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Gifts_GiftAssetId",
                table: "Gifts");

            migrationBuilder.DropColumn(
                name: "CopiesConverted",
                table: "Gifts");

            migrationBuilder.RenameColumn(
                name: "UnwrappedAssetId",
                table: "Gifts",
                newName: "SourceAssetId");

            migrationBuilder.RenameIndex(
                name: "IX_Gifts_UnwrappedAssetId",
                table: "Gifts",
                newName: "IX_Gifts_SourceAssetId");

            migrationBuilder.AddColumn<string>(
                name: "NewDescription",
                table: "Gifts",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NewName",
                table: "Gifts",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PublishedVersion",
                table: "Gifts",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceKind",
                table: "Gifts",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "UseSourceInfo",
                table: "Gifts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Gifts_GiftAssetId",
                table: "Gifts",
                column: "GiftAssetId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Gifts_GiftAssetId",
                table: "Gifts");

            migrationBuilder.DropColumn(
                name: "NewDescription",
                table: "Gifts");

            migrationBuilder.DropColumn(
                name: "NewName",
                table: "Gifts");

            migrationBuilder.DropColumn(
                name: "PublishedVersion",
                table: "Gifts");

            migrationBuilder.DropColumn(
                name: "SourceKind",
                table: "Gifts");

            migrationBuilder.DropColumn(
                name: "UseSourceInfo",
                table: "Gifts");

            migrationBuilder.RenameColumn(
                name: "SourceAssetId",
                table: "Gifts",
                newName: "UnwrappedAssetId");

            migrationBuilder.RenameIndex(
                name: "IX_Gifts_SourceAssetId",
                table: "Gifts",
                newName: "IX_Gifts_UnwrappedAssetId");

            migrationBuilder.AddColumn<int>(
                name: "CopiesConverted",
                table: "Gifts",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_Gifts_GiftAssetId",
                table: "Gifts",
                column: "GiftAssetId",
                unique: true);
        }
    }
}
