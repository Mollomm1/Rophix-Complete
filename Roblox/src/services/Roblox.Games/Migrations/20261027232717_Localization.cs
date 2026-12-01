using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Games.Migrations
{
    /// <inheritdoc />
    public partial class Localization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AutoTextCapture",
                table: "Universes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "LocalizationAssetId",
                table: "Universes",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<Guid>(
                name: "LocalizationTableId",
                table: "Universes",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceLanguage",
                table: "Universes",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "en");

            migrationBuilder.AddColumn<string>(
                name: "SupportedLanguages",
                table: "Universes",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "UseTranslatedContent",
                table: "Universes",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "LocalizationEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UniverseId = table.Column<long>(type: "bigint", nullable: false),
                    Hash = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Key = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Context = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Example = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Translations = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Updated = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocalizationEntries", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Universes_LocalizationTableId",
                table: "Universes",
                column: "LocalizationTableId");

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationEntries_UniverseId_Hash",
                table: "LocalizationEntries",
                columns: new[] { "UniverseId", "Hash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LocalizationEntries");

            migrationBuilder.DropIndex(
                name: "IX_Universes_LocalizationTableId",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "AutoTextCapture",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "LocalizationAssetId",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "LocalizationTableId",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "SourceLanguage",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "SupportedLanguages",
                table: "Universes");

            migrationBuilder.DropColumn(
                name: "UseTranslatedContent",
                table: "Universes");
        }
    }
}
