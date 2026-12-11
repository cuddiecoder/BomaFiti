using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations
{
    /// <inheritdoc />
    public partial class AddMpesaC2B : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "CompanyId",
                table: "MpesaTransactions",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<string>(
                name: "AccountReference",
                table: "MpesaTransactions",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReconciledByUserId",
                table: "MpesaTransactions",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Source",
                table: "MpesaTransactions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "TransId",
                table: "MpesaTransactions",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MpesaTransactions_Status",
                table: "MpesaTransactions",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_MpesaTransactions_TransId",
                table: "MpesaTransactions",
                column: "TransId",
                unique: true,
                filter: "\"TransId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MpesaTransactions_Status",
                table: "MpesaTransactions");

            migrationBuilder.DropIndex(
                name: "IX_MpesaTransactions_TransId",
                table: "MpesaTransactions");

            migrationBuilder.DropColumn(
                name: "AccountReference",
                table: "MpesaTransactions");

            migrationBuilder.DropColumn(
                name: "ReconciledByUserId",
                table: "MpesaTransactions");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "MpesaTransactions");

            migrationBuilder.DropColumn(
                name: "TransId",
                table: "MpesaTransactions");

            migrationBuilder.AlterColumn<int>(
                name: "CompanyId",
                table: "MpesaTransactions",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
