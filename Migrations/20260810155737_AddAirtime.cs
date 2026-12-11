using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BomaFiti.Migrations
{
    /// <inheritdoc />
    public partial class AddAirtime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AirtimeAppKey",
                table: "SmsAccounts",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AirtimeAppToken",
                table: "SmsAccounts",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AirtimeEnabled",
                table: "SmsAccounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "AirtimeDisbursements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    RecipientCount = table.Column<int>(type: "integer", nullable: false),
                    TotalAmountKes = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    AcceptedAmountKes = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    TotalDiscount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    AcceptedCount = table.Column<int>(type: "integer", nullable: false),
                    RejectedCount = table.Column<int>(type: "integer", nullable: false),
                    FailureReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AirtimeDisbursements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AirtimeDisbursements_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AirtimeRecipients",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AirtimeDisbursementId = table.Column<int>(type: "integer", nullable: false),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    Mobile = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AmountKes = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Accepted = table.Column<bool>(type: "boolean", nullable: false),
                    ResponseCode = table.Column<int>(type: "integer", nullable: true),
                    ResponseMessage = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RequestId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Discount = table.Column<decimal>(type: "numeric(10,4)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AirtimeRecipients", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AirtimeRecipients_AirtimeDisbursements_AirtimeDisbursementId",
                        column: x => x.AirtimeDisbursementId,
                        principalTable: "AirtimeDisbursements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AirtimeDisbursements_CompanyId_CreatedAtUtc",
                table: "AirtimeDisbursements",
                columns: new[] { "CompanyId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AirtimeRecipients_AirtimeDisbursementId",
                table: "AirtimeRecipients",
                column: "AirtimeDisbursementId");

            migrationBuilder.CreateIndex(
                name: "IX_AirtimeRecipients_CompanyId_CreatedAtUtc",
                table: "AirtimeRecipients",
                columns: new[] { "CompanyId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AirtimeRecipients_RequestId",
                table: "AirtimeRecipients",
                column: "RequestId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AirtimeRecipients");

            migrationBuilder.DropTable(
                name: "AirtimeDisbursements");

            migrationBuilder.DropColumn(
                name: "AirtimeAppKey",
                table: "SmsAccounts");

            migrationBuilder.DropColumn(
                name: "AirtimeAppToken",
                table: "SmsAccounts");

            migrationBuilder.DropColumn(
                name: "AirtimeEnabled",
                table: "SmsAccounts");
        }
    }
}
