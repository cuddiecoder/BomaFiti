using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations
{
    /// <inheritdoc />
    public partial class AddTenantAdvantaCredentials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AdvantaApiKey",
                table: "SmsAccounts",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AdvantaBalanceCheckedAtUtc",
                table: "SmsAccounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AdvantaPartnerId",
                table: "SmsAccounts",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AdvantaReportedBalance",
                table: "SmsAccounts",
                type: "numeric(18,4)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AdvantaApiKey",
                table: "SmsAccounts");

            migrationBuilder.DropColumn(
                name: "AdvantaBalanceCheckedAtUtc",
                table: "SmsAccounts");

            migrationBuilder.DropColumn(
                name: "AdvantaPartnerId",
                table: "SmsAccounts");

            migrationBuilder.DropColumn(
                name: "AdvantaReportedBalance",
                table: "SmsAccounts");
        }
    }
}
