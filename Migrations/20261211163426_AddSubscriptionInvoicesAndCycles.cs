using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BomaFiti.Migrations
{
    /// <inheritdoc />
    public partial class AddSubscriptionInvoicesAndCycles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AutoDisconnectEnabled",
                table: "CompanySubscriptions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "AutoDisconnectedAtUtc",
                table: "CompanySubscriptions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AutomaticBillingEnabled",
                table: "CompanySubscriptions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "BillingCycleMonths",
                table: "CompanySubscriptions",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "DisconnectAfterUnpaidMonths",
                table: "CompanySubscriptions",
                type: "integer",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextBillingAtUtc",
                table: "CompanySubscriptions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CompanySubscriptionInvoices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanySubscriptionId = table.Column<int>(type: "integer", nullable: false),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    PeriodStartUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PeriodEndUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IssuedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DueAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    AmountPaid = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanySubscriptionInvoices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompanySubscriptionInvoices_CompanySubscriptions_CompanySub~",
                        column: x => x.CompanySubscriptionId,
                        principalTable: "CompanySubscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CompanySubscriptionPayments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    InvoiceId = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    PaidAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RecordedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanySubscriptionPayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompanySubscriptionPayments_CompanySubscriptionInvoices_Inv~",
                        column: x => x.InvoiceId,
                        principalTable: "CompanySubscriptionInvoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CompanySubscriptionInvoices_CompanySubscriptionId_PeriodSta~",
                table: "CompanySubscriptionInvoices",
                columns: new[] { "CompanySubscriptionId", "PeriodStartUtc" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompanySubscriptionPayments_InvoiceId",
                table: "CompanySubscriptionPayments",
                column: "InvoiceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompanySubscriptionPayments");

            migrationBuilder.DropTable(
                name: "CompanySubscriptionInvoices");

            migrationBuilder.DropColumn(
                name: "AutoDisconnectEnabled",
                table: "CompanySubscriptions");

            migrationBuilder.DropColumn(
                name: "AutoDisconnectedAtUtc",
                table: "CompanySubscriptions");

            migrationBuilder.DropColumn(
                name: "AutomaticBillingEnabled",
                table: "CompanySubscriptions");

            migrationBuilder.DropColumn(
                name: "BillingCycleMonths",
                table: "CompanySubscriptions");

            migrationBuilder.DropColumn(
                name: "DisconnectAfterUnpaidMonths",
                table: "CompanySubscriptions");

            migrationBuilder.DropColumn(
                name: "NextBillingAtUtc",
                table: "CompanySubscriptions");
        }
    }
}
