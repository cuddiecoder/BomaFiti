using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations.BomaDb
{
    /// <inheritdoc />
    public partial class ExpandBomaReadingAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "NewMeterReset",
                table: "WaterMeterReadingAudits",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "NewPreviousReading",
                table: "WaterMeterReadingAudits",
                type: "numeric(12,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "PreviousMeterReset",
                table: "WaterMeterReadingAudits",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "PreviousPreviousReading",
                table: "WaterMeterReadingAudits",
                type: "numeric(12,2)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NewMeterReset",
                table: "WaterMeterReadingAudits");

            migrationBuilder.DropColumn(
                name: "NewPreviousReading",
                table: "WaterMeterReadingAudits");

            migrationBuilder.DropColumn(
                name: "PreviousMeterReset",
                table: "WaterMeterReadingAudits");

            migrationBuilder.DropColumn(
                name: "PreviousPreviousReading",
                table: "WaterMeterReadingAudits");
        }
    }
}
