using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BomaFiti.Migrations.BomaDb
{
    /// <inheritdoc />
    public partial class AddBomaPropertyBillingAndReadingAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PropertyId",
                table: "WaterRateSettings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsEstimated",
                table: "WaterMeterReadings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "MonthStart",
                table: "WaterMeterReadings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HelpPhone",
                table: "Properties",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentInstructions",
                table: "Properties",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "Leases",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "WaterCurrentReading",
                table: "Invoices",
                type: "numeric(12,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "WaterEstimated",
                table: "Invoices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "WaterPreviousReading",
                table: "Invoices",
                type: "numeric(12,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "WaterRate",
                table: "Invoices",
                type: "numeric(12,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "WaterUnits",
                table: "Invoices",
                type: "numeric(12,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "FinancialRecordRetentionYears",
                table: "CompanySettings",
                type: "integer",
                nullable: false,
                defaultValue: 7);

            migrationBuilder.Sql(@"
                INSERT INTO ""WaterRateSettings"" (""CompanyId"", ""RatePerUnit"", ""EffectiveFrom"", ""EffectiveTo"", ""PropertyId"")
                SELECT r.""CompanyId"", r.""RatePerUnit"", r.""EffectiveFrom"", r.""EffectiveTo"", p.""Id""
                FROM ""WaterRateSettings"" r
                JOIN ""Properties"" p ON p.""CompanyId"" = r.""CompanyId""
                WHERE r.""PropertyId"" IS NULL");

            // Only assign a month key where the old data has one unambiguous
            // reading for that unit/month. Duplicate legacy rows stay intact
            // and null so this migration never discards or rewrites them.
            migrationBuilder.Sql(@"
                WITH unique_months AS (
                    SELECT ""UnitId"", date_trunc('month', ""ReadingDate"" AT TIME ZONE 'UTC') AT TIME ZONE 'UTC' AS month_start
                    FROM ""WaterMeterReadings""
                    GROUP BY ""UnitId"", date_trunc('month', ""ReadingDate"" AT TIME ZONE 'UTC') AT TIME ZONE 'UTC'
                    HAVING count(*) = 1
                )
                UPDATE ""WaterMeterReadings"" r
                SET ""MonthStart"" = u.month_start
                FROM unique_months u
                WHERE r.""UnitId"" = u.""UnitId""
                  AND (date_trunc('month', r.""ReadingDate"" AT TIME ZONE 'UTC') AT TIME ZONE 'UTC') = u.month_start");

            // Preserve useful water detail for already-issued invoices from
            // their stored lines and linked reading records.
            migrationBuilder.Sql(@"
                UPDATE ""Invoices"" i SET
                    ""WaterUnits"" = COALESCE((SELECT sum(l.""Quantity"") FROM ""InvoiceLines"" l WHERE l.""InvoiceId"" = i.""Id"" AND l.""LineType"" = 1), 0),
                    ""WaterRate"" = COALESCE((SELECT l.""UnitPrice"" FROM ""InvoiceLines"" l WHERE l.""InvoiceId"" = i.""Id"" AND l.""LineType"" = 1 ORDER BY l.""SortOrder"" LIMIT 1), 0),
                    ""WaterPreviousReading"" = COALESCE((SELECT r.""PreviousReading"" FROM ""WaterMeterReadings"" r WHERE r.""InvoiceId"" = i.""Id"" ORDER BY r.""Id"" LIMIT 1), 0),
                    ""WaterCurrentReading"" = COALESCE((SELECT r.""CurrentReading"" FROM ""WaterMeterReadings"" r WHERE r.""InvoiceId"" = i.""Id"" ORDER BY r.""Id"" DESC LIMIT 1), 0)");
            migrationBuilder.Sql(@"UPDATE ""Leases"" SET ""Status"" = 2 WHERE ""IsActive"" = false");

            migrationBuilder.CreateTable(
                name: "WaterMeterReadingAudits",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ReadingId = table.Column<int>(type: "integer", nullable: false),
                    PreviousCurrentReading = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    NewCurrentReading = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    PreviousUnitsConsumed = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    NewUnitsConsumed = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    ChangedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    ChangedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WaterMeterReadingAudits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WaterMeterReadingAudits_WaterMeterReadings_ReadingId",
                        column: x => x.ReadingId,
                        principalTable: "WaterMeterReadings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WaterRateSettings_PropertyId",
                table: "WaterRateSettings",
                column: "PropertyId");

            migrationBuilder.CreateIndex(
                name: "IX_WaterMeterReadings_UnitId_MonthStart",
                table: "WaterMeterReadings",
                columns: new[] { "UnitId", "MonthStart" },
                unique: true,
                filter: "\"MonthStart\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_WaterMeterReadingAudits_ReadingId",
                table: "WaterMeterReadingAudits",
                column: "ReadingId");

            migrationBuilder.AddForeignKey(
                name: "FK_WaterRateSettings_Properties_PropertyId",
                table: "WaterRateSettings",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WaterRateSettings_Properties_PropertyId",
                table: "WaterRateSettings");

            migrationBuilder.DropTable(
                name: "WaterMeterReadingAudits");

            migrationBuilder.DropIndex(
                name: "IX_WaterRateSettings_PropertyId",
                table: "WaterRateSettings");

            migrationBuilder.DropIndex(
                name: "IX_WaterMeterReadings_UnitId_MonthStart",
                table: "WaterMeterReadings");

            migrationBuilder.DropColumn(
                name: "PropertyId",
                table: "WaterRateSettings");

            migrationBuilder.DropColumn(
                name: "IsEstimated",
                table: "WaterMeterReadings");

            migrationBuilder.DropColumn(
                name: "MonthStart",
                table: "WaterMeterReadings");

            migrationBuilder.DropColumn(
                name: "HelpPhone",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "PaymentInstructions",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "Leases");

            migrationBuilder.DropColumn(
                name: "WaterCurrentReading",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "WaterEstimated",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "WaterPreviousReading",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "WaterRate",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "WaterUnits",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "FinancialRecordRetentionYears",
                table: "CompanySettings");
        }
    }
}
