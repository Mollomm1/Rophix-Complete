using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.PrivateMessages.Migrations
{
    /// <inheritdoc />
    public partial class MessageIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Messages_RecipientId_RecipientArchived_IsRead",
                table: "Messages",
                columns: new[] { "RecipientId", "RecipientArchived", "IsRead" });

            migrationBuilder.CreateIndex(
                name: "IX_Messages_SenderId_SenderArchived",
                table: "Messages",
                columns: new[] { "SenderId", "SenderArchived" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Messages_RecipientId_RecipientArchived_IsRead",
                table: "Messages");

            migrationBuilder.DropIndex(
                name: "IX_Messages_SenderId_SenderArchived",
                table: "Messages");
        }
    }
}
