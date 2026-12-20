using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanySmsProviderConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomSmsGatewaySettingsProtected",
                table: "SmsAccounts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SmsProvider",
                table: "SmsAccounts",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Advanta");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CustomSmsGatewaySettingsProtected",
                table: "SmsAccounts");

            migrationBuilder.DropColumn(
                name: "SmsProvider",
                table: "SmsAccounts");
        }
    }
}
