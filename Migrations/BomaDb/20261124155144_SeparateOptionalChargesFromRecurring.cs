using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations.BomaDb
{
    /// <inheritdoc />
    public partial class SeparateOptionalChargesFromRecurring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsMandatory",
                table: "ChargeTypes",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.Sql(@"
UPDATE ""ChargeTypes"" AS ct
SET ""IsMandatory"" = FALSE
WHERE EXISTS (
    SELECT 1 FROM ""ChargeTypeAssignments"" AS a
    WHERE a.""ChargeTypeId"" = ct.""Id"" AND a.""IsMandatory"" = FALSE
);

UPDATE ""ChargeTypeAssignments"" AS a
SET ""IsActive"" = FALSE
FROM ""ChargeTypes"" AS ct
WHERE a.""ChargeTypeId"" = ct.""Id"" AND ct.""IsMandatory"" = FALSE;
");

            migrationBuilder.DropColumn(
                name: "IsMandatory",
                table: "ChargeTypeAssignments");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsMandatory",
                table: "ChargeTypeAssignments",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.Sql(@"
UPDATE ""ChargeTypeAssignments"" AS a
SET ""IsMandatory"" = FALSE
FROM ""ChargeTypes"" AS ct
WHERE a.""ChargeTypeId"" = ct.""Id"" AND ct.""IsMandatory"" = FALSE;
");

            migrationBuilder.DropColumn(
                name: "IsMandatory",
                table: "ChargeTypes");
        }
    }
}
