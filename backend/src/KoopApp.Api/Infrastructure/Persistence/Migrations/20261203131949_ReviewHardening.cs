using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KoopApp.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReviewHardening : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "FamilyExpiresAtUtc",
                table: "RefreshTokens",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            // Mevcut aileler için mutlak ömür: ilk token'ın üretiminden 90 gün (aile başına en eski token).
            migrationBuilder.Sql("""
                UPDATE "RefreshTokens" t
                SET "FamilyExpiresAtUtc" = f."FirstCreated" + interval '90 days'
                FROM (SELECT "FamilyId", MIN("CreatedAtUtc") AS "FirstCreated" FROM "RefreshTokens" GROUP BY "FamilyId") f
                WHERE t."FamilyId" = f."FamilyId";
                """);

            // Admin'in mali veriye dolaylı erişimini kapatma (docs/roller-ve-izinler.md, dipnot 5): seed var olan rollere dokunmadığı
            // için Admin rolünden Excel içe aktarma izni BİLİNÇLİ veri migration'ıyla kaldırılır.
            migrationBuilder.Sql("""
                DELETE FROM "RoleClaims" rc USING "Roles" r
                WHERE rc."RoleId" = r."Id" AND r."Name" = 'Admin'
                  AND rc."ClaimType" = 'permission' AND rc."ClaimValue" = 'Members.Records.Import';
                """);

            migrationBuilder.CreateTable(
                name: "LoginThrottles",
                columns: table => new
                {
                    NationalIdHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FailedCount = table.Column<int>(type: "integer", nullable: false),
                    LockedUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoginThrottles", x => x.NationalIdHash);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LoginThrottles");

            migrationBuilder.DropColumn(
                name: "FamilyExpiresAtUtc",
                table: "RefreshTokens");
        }
    }
}
