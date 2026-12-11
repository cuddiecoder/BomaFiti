using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BomaFiti.Migrations.BomaDb
{
    /// <inheritdoc />
    public partial class AddWaterBillsAndCompanyCommunicationSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PaymentAllocations_PaymentId_InvoiceId",
                table: "PaymentAllocations");

            migrationBuilder.AlterColumn<int>(
                name: "InvoiceId",
                table: "PaymentAllocations",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "Type",
                table: "PaymentAllocations",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "WaterBillId",
                table: "PaymentAllocations",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WaterBillId",
                table: "Invoices",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SendWaterBillEmail",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SendWaterBillSms",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SendWaterBillWhatsApp",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppAccessTokenProtected",
                table: "CompanySettings",
                type: "character varying(1500)",
                maxLength: 1500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppGraphApiVersion",
                table: "CompanySettings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppInvoiceTemplateName",
                table: "CompanySettings",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppLanguageCode",
                table: "CompanySettings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppPhoneNumberId",
                table: "CompanySettings",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppReceiptTemplateName",
                table: "CompanySettings",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppWaterBillTemplateName",
                table: "CompanySettings",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "WaterBills",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    LeaseId = table.Column<int>(type: "integer", nullable: false),
                    ReadingId = table.Column<int>(type: "integer", nullable: false),
                    UsageMonth = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IssuedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Units = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    Rate = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(12,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WaterBills", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WaterBills_Leases_LeaseId",
                        column: x => x.LeaseId,
                        principalTable: "Leases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WaterBills_WaterMeterReadings_ReadingId",
                        column: x => x.ReadingId,
                        principalTable: "WaterMeterReadings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WaterBillNotices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WaterBillId = table.Column<int>(type: "integer", nullable: false),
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
                    table.PrimaryKey("PK_WaterBillNotices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WaterBillNotices_WaterBills_WaterBillId",
                        column: x => x.WaterBillId,
                        principalTable: "WaterBills",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocations_PaymentId_InvoiceId_Type",
                table: "PaymentAllocations",
                columns: new[] { "PaymentId", "InvoiceId", "Type" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocations_PaymentId_WaterBillId",
                table: "PaymentAllocations",
                columns: new[] { "PaymentId", "WaterBillId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocations_WaterBillId",
                table: "PaymentAllocations",
                column: "WaterBillId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PaymentAllocations_OneTarget",
                table: "PaymentAllocations",
                sql: "(\"InvoiceId\" IS NOT NULL AND \"WaterBillId\" IS NULL) OR (\"InvoiceId\" IS NULL AND \"WaterBillId\" IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_WaterBillId",
                table: "Invoices",
                column: "WaterBillId");

            migrationBuilder.CreateIndex(
                name: "IX_WaterBillNotices_WaterBillId_Channel",
                table: "WaterBillNotices",
                columns: new[] { "WaterBillId", "Channel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WaterBills_CompanyId_UsageMonth",
                table: "WaterBills",
                columns: new[] { "CompanyId", "UsageMonth" });

            migrationBuilder.CreateIndex(
                name: "IX_WaterBills_LeaseId",
                table: "WaterBills",
                column: "LeaseId");

            migrationBuilder.CreateIndex(
                name: "IX_WaterBills_ReadingId",
                table: "WaterBills",
                column: "ReadingId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_WaterBills_WaterBillId",
                table: "Invoices",
                column: "WaterBillId",
                principalTable: "WaterBills",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentAllocations_WaterBills_WaterBillId",
                table: "PaymentAllocations",
                column: "WaterBillId",
                principalTable: "WaterBills",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_WaterBills_WaterBillId",
                table: "Invoices");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentAllocations_WaterBills_WaterBillId",
                table: "PaymentAllocations");

            migrationBuilder.DropTable(
                name: "WaterBillNotices");

            migrationBuilder.DropTable(
                name: "WaterBills");

            migrationBuilder.DropIndex(
                name: "IX_PaymentAllocations_PaymentId_InvoiceId_Type",
                table: "PaymentAllocations");

            migrationBuilder.DropIndex(
                name: "IX_PaymentAllocations_PaymentId_WaterBillId",
                table: "PaymentAllocations");

            migrationBuilder.DropIndex(
                name: "IX_PaymentAllocations_WaterBillId",
                table: "PaymentAllocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PaymentAllocations_OneTarget",
                table: "PaymentAllocations");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_WaterBillId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "PaymentAllocations");

            migrationBuilder.DropColumn(
                name: "WaterBillId",
                table: "PaymentAllocations");

            migrationBuilder.DropColumn(
                name: "WaterBillId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "SendWaterBillEmail",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "SendWaterBillSms",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "SendWaterBillWhatsApp",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppAccessTokenProtected",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppGraphApiVersion",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppInvoiceTemplateName",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppLanguageCode",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppPhoneNumberId",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppReceiptTemplateName",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppWaterBillTemplateName",
                table: "CompanySettings");

            migrationBuilder.AlterColumn<int>(
                name: "InvoiceId",
                table: "PaymentAllocations",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocations_PaymentId_InvoiceId",
                table: "PaymentAllocations",
                columns: new[] { "PaymentId", "InvoiceId" },
                unique: true);
        }
    }
}
