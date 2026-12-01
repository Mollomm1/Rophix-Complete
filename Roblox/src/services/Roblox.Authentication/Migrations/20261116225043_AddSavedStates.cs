using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Authentication.Migrations
{
    /// <inheritdoc />
    public partial class AddSavedStates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SavedStates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Processing = table.Column<bool>(type: "bit", nullable: false),
                    username = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    passwordHash = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    gender = table.Column<int>(type: "int", nullable: true),
                    birthday = table.Column<DateTime>(type: "datetime2", nullable: true),
                    isTosAgreementBoxChecked = table.Column<bool>(type: "bit", nullable: false),
                    email = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    locale = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    assetIds = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    bodyColorId = table.Column<int>(type: "int", nullable: false),
                    bodyTypeScale = table.Column<double>(type: "float", nullable: false),
                    headScale = table.Column<double>(type: "float", nullable: false),
                    heightScale = table.Column<double>(type: "float", nullable: false),
                    widthScale = table.Column<double>(type: "float", nullable: false),
                    proportionScale = table.Column<double>(type: "float", nullable: false),
                    referralData = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    agreementIds = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    identityVerificationResultToken = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    secureAuthenticationIntent = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    otpSession = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    captchaId = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    captchaToken = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    captchaProvider = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    challengeId = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedStates", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SavedStates");
        }
    }
}
