using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Economy.Migrations
{
    /// <inheritdoc />
    public partial class TransactionItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ItemId",
                table: "Transactions",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ItemName",
                table: "Transactions",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ItemType",
                table: "Transactions",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ItemId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "ItemName",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "ItemType",
                table: "Transactions");
        }
    }
}
