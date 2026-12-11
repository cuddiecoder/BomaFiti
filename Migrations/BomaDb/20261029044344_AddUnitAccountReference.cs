using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations.BomaDb
{
    /// <inheritdoc />
    public partial class AddUnitAccountReference : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Units_PropertyId",
                table: "Units");

            migrationBuilder.AddColumn<string>(
                name: "AccountReference",
                table: "Units",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.Sql(@"UPDATE ""Units"" SET ""AccountReference"" = upper(regexp_replace(""UnitNumber"", '[^A-Za-z0-9]', '', 'g'));");

            migrationBuilder.CreateIndex(
                name: "IX_Units_PropertyId_AccountReference",
                table: "Units",
                columns: new[] { "PropertyId", "AccountReference" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Units_PropertyId_AccountReference",
                table: "Units");

            migrationBuilder.DropColumn(
                name: "AccountReference",
                table: "Units");

            migrationBuilder.CreateIndex(
                name: "IX_Units_PropertyId",
                table: "Units",
                column: "PropertyId");
        }
    }
}
