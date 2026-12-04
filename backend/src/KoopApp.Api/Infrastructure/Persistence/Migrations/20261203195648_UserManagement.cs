using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KoopApp.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UserManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PasswordResetBlockedUntilUtc",
                table: "Users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RoleAssignmentProposals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProposedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProposedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    DecidedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoleAssignmentProposals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RoleAssignmentProposals_Roles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "Roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RoleAssignmentProposals_Users_DecidedByUserId",
                        column: x => x.DecidedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RoleAssignmentProposals_Users_ProposedByUserId",
                        column: x => x.ProposedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RoleAssignmentProposals_Users_TargetUserId",
                        column: x => x.TargetUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_PhoneNumber",
                table: "Users",
                column: "PhoneNumber",
                unique: true,
                filter: "\"PhoneNumber\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RoleAssignmentProposals_DecidedByUserId",
                table: "RoleAssignmentProposals",
                column: "DecidedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RoleAssignmentProposals_ProposedByUserId",
                table: "RoleAssignmentProposals",
                column: "ProposedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RoleAssignmentProposals_RoleId",
                table: "RoleAssignmentProposals",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "IX_RoleAssignmentProposals_Status_ProposedAtUtc",
                table: "RoleAssignmentProposals",
                columns: new[] { "Status", "ProposedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_RoleAssignmentProposals_TargetUserId_RoleId",
                table: "RoleAssignmentProposals",
                columns: new[] { "TargetUserId", "RoleId" },
                unique: true,
                filter: "\"Status\" = 'Pending'");

            // Yeni izinlerin MEVCUT rollere verilmesi (docs/roller-ve-izinler.md, ilke 9 ve 10). Seed var olan rolün izinlerine dokunmadığı için
            // bu bilinçli bir veri migration'ıdır. İdempotent: izin zaten varsa tekrar eklenmez. Admin'e MALİ izin eklenmez; bu migration
            // yalnızca Çalışan/Muhasebe (telefon) ve Yönetim Kurulu (mali rol onayı) rollerine yazar. Uygulama açılışında ayrıca denetlenir
            // (RoleInvariantVerifier).
            migrationBuilder.Sql("""
                INSERT INTO "RoleClaims" ("RoleId", "ClaimType", "ClaimValue")
                SELECT r."Id", 'permission', g."Permission"
                FROM "Roles" r
                JOIN (VALUES
                    ('Employee',   'Members.Phone.Change'),
                    ('Accounting', 'Members.Phone.Change'),
                    ('Board',      'Users.Roles.ApproveFinancial')
                ) AS g("RoleName", "Permission") ON g."RoleName" = r."Name"
                WHERE NOT EXISTS (
                    SELECT 1 FROM "RoleClaims" rc
                    WHERE rc."RoleId" = r."Id" AND rc."ClaimType" = 'permission' AND rc."ClaimValue" = g."Permission");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM "RoleClaims"
                WHERE "ClaimType" = 'permission' AND "ClaimValue" IN ('Members.Phone.Change', 'Users.Roles.ApproveFinancial');
                """);

            migrationBuilder.DropTable(
                name: "RoleAssignmentProposals");

            migrationBuilder.DropIndex(
                name: "IX_Users_PhoneNumber",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "PasswordResetBlockedUntilUtc",
                table: "Users");
        }
    }
}
