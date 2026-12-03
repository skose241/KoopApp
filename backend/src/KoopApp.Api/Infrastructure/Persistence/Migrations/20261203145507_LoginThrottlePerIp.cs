using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KoopApp.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LoginThrottlePerIp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Geçici sayaç satırları (IP bilgisi yok); silinir, yeni anahtar yapısı için taşınacak anlamlı veri yoktur.
            migrationBuilder.Sql("DELETE FROM \"LoginThrottles\";");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LoginThrottles",
                table: "LoginThrottles");

            migrationBuilder.AddColumn<string>(
                name: "IpHash",
                table: "LoginThrottles",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LoginThrottles",
                table: "LoginThrottles",
                columns: new[] { "NationalIdHash", "IpHash" });

            migrationBuilder.CreateTable(
                name: "LoginNationalIdThrottles",
                columns: table => new
                {
                    NationalIdHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FailedCount = table.Column<int>(type: "integer", nullable: false),
                    WindowStartUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LockedUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoginNationalIdThrottles", x => x.NationalIdHash);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM \"LoginThrottles\";"); // (TC, IP) satırları tek TC anahtarına indirgenemez
            migrationBuilder.DropTable(
                name: "LoginNationalIdThrottles");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LoginThrottles",
                table: "LoginThrottles");

            migrationBuilder.DropColumn(
                name: "IpHash",
                table: "LoginThrottles");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LoginThrottles",
                table: "LoginThrottles",
                column: "NationalIdHash");
        }
    }
}
