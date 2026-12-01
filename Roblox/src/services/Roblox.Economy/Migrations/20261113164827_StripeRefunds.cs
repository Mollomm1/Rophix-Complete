using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Economy.Migrations
{
    /// <inheritdoc />
    public partial class StripeRefunds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Dispute",
                table: "Orders",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentRef",
                table: "Orders",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "RefundedCents",
                table: "Orders",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "ReversedRobux",
                table: "Orders",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "ReversedStarCents",
                table: "Orders",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_PaymentRef",
                table: "Orders",
                column: "PaymentRef",
                filter: "[PaymentRef] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_PaymentRef",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "Dispute",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PaymentRef",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "RefundedCents",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ReversedRobux",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ReversedStarCents",
                table: "Orders");
        }
    }
}
