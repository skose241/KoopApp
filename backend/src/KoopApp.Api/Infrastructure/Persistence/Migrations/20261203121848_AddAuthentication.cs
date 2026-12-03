using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KoopApp.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthentication : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ConsecutiveLockoutCount",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "NationalIdEncrypted",
                table: "Users",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NationalIdHash",
                table: "Users",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            // VERİ TAŞIMA: TC tek doğruluk kaynağı olarak kullanıcıya taşınır (üyenin hesabına). Sütunlar silinmeden ÖNCE kopyalanır.
            migrationBuilder.Sql("""
                UPDATE "Users" u
                SET "NationalIdEncrypted" = m."NationalIdEncrypted", "NationalIdHash" = m."NationalIdHash"
                FROM "Members" m
                WHERE m."UserId" = u."Id";
                """);

            // Kilitleme eskiden hiçbir hesapta açık değildi (Identity varsayılanı false); 5 yanlış şifre kuralı işlesin diye hepsi açılır.
            migrationBuilder.Sql("""UPDATE "Users" SET "LockoutEnabled" = TRUE;""");

            migrationBuilder.DropIndex(
                name: "IX_Members_NationalIdHash",
                table: "Members");

            migrationBuilder.DropColumn(
                name: "NationalIdEncrypted",
                table: "Members");

            migrationBuilder.DropColumn(
                name: "NationalIdHash",
                table: "Members");

            migrationBuilder.CreateTable(
                name: "OtpChallenges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Purpose = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    NationalIdHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PhoneHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CodeHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FailedAttempts = table.Column<int>(type: "integer", nullable: false),
                    ConsumedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SetupTokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SetupTokenExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SetupTokenUsedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OtpChallenges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RefreshTokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UsedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RefreshTokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RefreshTokens_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_NationalIdHash",
                table: "Users",
                column: "NationalIdHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OtpChallenges_NationalIdHash_CreatedAtUtc",
                table: "OtpChallenges",
                columns: new[] { "NationalIdHash", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OtpChallenges_PhoneHash_CreatedAtUtc",
                table: "OtpChallenges",
                columns: new[] { "PhoneHash", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OtpChallenges_SetupTokenHash",
                table: "OtpChallenges",
                column: "SetupTokenHash",
                unique: true,
                filter: "\"SetupTokenHash\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_FamilyId",
                table: "RefreshTokens",
                column: "FamilyId");

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_TokenHash",
                table: "RefreshTokens",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_UserId",
                table: "RefreshTokens",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OtpChallenges");

            migrationBuilder.DropTable(
                name: "RefreshTokens");

            migrationBuilder.AddColumn<string>(
                name: "NationalIdEncrypted",
                table: "Members",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "NationalIdHash",
                table: "Members",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("""
                UPDATE "Members" m
                SET "NationalIdEncrypted" = u."NationalIdEncrypted", "NationalIdHash" = u."NationalIdHash"
                FROM "Users" u
                WHERE m."UserId" = u."Id" AND u."NationalIdHash" IS NOT NULL;
                """);

            migrationBuilder.DropIndex(
                name: "IX_Users_NationalIdHash",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ConsecutiveLockoutCount",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "NationalIdEncrypted",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "NationalIdHash",
                table: "Users");

            migrationBuilder.CreateIndex(
                name: "IX_Members_NationalIdHash",
                table: "Members",
                column: "NationalIdHash",
                unique: true);
        }
    }
}
