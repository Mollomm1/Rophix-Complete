using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Authentication.Migrations
{
    /// <summary>
    /// One Credentials row per user. A users database that was reset handed out ids whose old password rows were still
    /// here, and login read the old row. Extra rows go to Credentials_Removed (newest row kept) before the index.
    /// </summary>
    public partial class UniqueCredentialUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF OBJECT_ID('dbo.Credentials_Removed') IS NULL
    CREATE TABLE dbo.Credentials_Removed (Id bigint NOT NULL, UserId bigint NOT NULL, PasswordHash nvarchar(max) NOT NULL, BanReason nvarchar(max) NULL, IsBanned bit NOT NULL);
WITH d AS (SELECT Id, ROW_NUMBER() OVER (PARTITION BY UserId ORDER BY Id DESC) rn FROM dbo.Credentials)
INSERT INTO dbo.Credentials_Removed (Id, UserId, PasswordHash, BanReason, IsBanned)
    SELECT c.Id, c.UserId, c.PasswordHash, c.BanReason, c.IsBanned FROM dbo.Credentials c JOIN d ON d.Id = c.Id WHERE d.rn > 1;
DELETE c FROM dbo.Credentials c WHERE c.Id IN (SELECT Id FROM dbo.Credentials_Removed);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Credentials_UserId' AND object_id = OBJECT_ID('dbo.Credentials'))
    CREATE UNIQUE INDEX IX_Credentials_UserId ON dbo.Credentials (UserId);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_Credentials_UserId", table: "Credentials");
        }
    }
}
