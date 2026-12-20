using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations.BomaDb
{
    /// <inheritdoc />
    public partial class AddRecurringChargeScopeConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChargeTypeAssignments_ChargeTypeId",
                table: "ChargeTypeAssignments");

            migrationBuilder.CreateIndex(
                name: "IX_ChargeTypeAssignments_ChargeTypeId",
                table: "ChargeTypeAssignments",
                column: "ChargeTypeId",
                unique: true,
                filter: "\"IsActive\" = TRUE AND \"AppliesCompanyWide\" = TRUE");

            migrationBuilder.CreateIndex(
                name: "IX_ChargeTypeAssignments_ChargeTypeId_BlockId",
                table: "ChargeTypeAssignments",
                columns: new[] { "ChargeTypeId", "BlockId" },
                unique: true,
                filter: "\"IsActive\" = TRUE AND \"BlockId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChargeTypeAssignments_ChargeTypeId_LeaseId",
                table: "ChargeTypeAssignments",
                columns: new[] { "ChargeTypeId", "LeaseId" },
                unique: true,
                filter: "\"IsActive\" = TRUE AND \"LeaseId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChargeTypeAssignments_ChargeTypeId_PropertyId",
                table: "ChargeTypeAssignments",
                columns: new[] { "ChargeTypeId", "PropertyId" },
                unique: true,
                filter: "\"IsActive\" = TRUE AND \"PropertyId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChargeTypeAssignments_ChargeTypeId_UnitId",
                table: "ChargeTypeAssignments",
                columns: new[] { "ChargeTypeId", "UnitId" },
                unique: true,
                filter: "\"IsActive\" = TRUE AND \"UnitId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChargeTypeAssignments_ChargeTypeId",
                table: "ChargeTypeAssignments");

            migrationBuilder.DropIndex(
                name: "IX_ChargeTypeAssignments_ChargeTypeId_BlockId",
                table: "ChargeTypeAssignments");

            migrationBuilder.DropIndex(
                name: "IX_ChargeTypeAssignments_ChargeTypeId_LeaseId",
                table: "ChargeTypeAssignments");

            migrationBuilder.DropIndex(
                name: "IX_ChargeTypeAssignments_ChargeTypeId_PropertyId",
                table: "ChargeTypeAssignments");

            migrationBuilder.DropIndex(
                name: "IX_ChargeTypeAssignments_ChargeTypeId_UnitId",
                table: "ChargeTypeAssignments");

            migrationBuilder.CreateIndex(
                name: "IX_ChargeTypeAssignments_ChargeTypeId",
                table: "ChargeTypeAssignments",
                column: "ChargeTypeId");
        }
    }
}
