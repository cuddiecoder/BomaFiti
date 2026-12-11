using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations.BomaDb
{
    /// <inheritdoc />
    public partial class AddTenantSpecificChargeAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsMandatory",
                table: "ChargeTypeAssignments",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "LeaseId",
                table: "ChargeTypeAssignments",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChargeTypeAssignments_LeaseId",
                table: "ChargeTypeAssignments",
                column: "LeaseId");

            migrationBuilder.AddForeignKey(
                name: "FK_ChargeTypeAssignments_Leases_LeaseId",
                table: "ChargeTypeAssignments",
                column: "LeaseId",
                principalTable: "Leases",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ChargeTypeAssignments_Leases_LeaseId",
                table: "ChargeTypeAssignments");

            migrationBuilder.DropIndex(
                name: "IX_ChargeTypeAssignments_LeaseId",
                table: "ChargeTypeAssignments");

            migrationBuilder.DropColumn(
                name: "IsMandatory",
                table: "ChargeTypeAssignments");

            migrationBuilder.DropColumn(
                name: "LeaseId",
                table: "ChargeTypeAssignments");
        }
    }
}
