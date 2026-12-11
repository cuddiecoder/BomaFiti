using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations.BomaDb
{
    /// <inheritdoc />
    public partial class AddBomaCompanyHelpPhone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HelpPhone",
                table: "CompanySettings",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HelpPhone",
                table: "CompanySettings");
        }
    }
}
