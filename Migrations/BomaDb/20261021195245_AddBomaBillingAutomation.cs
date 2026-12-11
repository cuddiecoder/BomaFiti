using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BomaFiti.Migrations.BomaDb
{
    /// <inheritdoc />
    public partial class AddBomaBillingAutomation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BillingRunTime",
                table: "CompanySettings",
                type: "character varying(5)",
                maxLength: 5,
                nullable: false,
                defaultValue: "08:00");

            migrationBuilder.AddColumn<string>(
                name: "InvoiceSenderName",
                table: "CompanySettings",
                type: "character varying(150)",
                maxLength: 150,
                nullable: false,
                defaultValue: "Boma Fiti");

            migrationBuilder.AddColumn<string>(
                name: "PaymentInstructions",
                table: "CompanySettings",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SendInvoiceEmail",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "SendInvoiceSms",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "SmsPaymentLine",
                table: "CompanySettings",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BillingRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    InvoicesCreated = table.Column<int>(type: "integer", nullable: false),
                    InvoicesSkipped = table.Column<int>(type: "integer", nullable: false),
                    InvoicesFailed = table.Column<int>(type: "integer", nullable: false),
                    NoticesSent = table.Column<int>(type: "integer", nullable: false),
                    NoticesFailed = table.Column<int>(type: "integer", nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BillingRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InvoiceNotices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    InvoiceId = table.Column<int>(type: "integer", nullable: false),
                    Channel = table.Column<int>(type: "integer", nullable: false),
                    Recipient = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ProviderReference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoiceNotices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InvoiceNotices_Invoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BillingRuns_CompanyId_PeriodStart",
                table: "BillingRuns",
                columns: new[] { "CompanyId", "PeriodStart" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceNotices_InvoiceId_Channel",
                table: "InvoiceNotices",
                columns: new[] { "InvoiceId", "Channel" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BillingRuns");

            migrationBuilder.DropTable(
                name: "InvoiceNotices");

            migrationBuilder.DropColumn(
                name: "BillingRunTime",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "InvoiceSenderName",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "PaymentInstructions",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "SendInvoiceEmail",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "SendInvoiceSms",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "SmsPaymentLine",
                table: "CompanySettings");
        }
    }
}
