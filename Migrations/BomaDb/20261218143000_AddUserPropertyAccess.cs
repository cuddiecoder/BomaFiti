using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Trustline.Boma.Data;

#nullable disable

namespace BomaFiti.Migrations.BomaDb;

[DbContext(typeof(BomaDbContext))]
[Migration("20261218143000_AddUserPropertyAccess")]
public sealed class AddUserPropertyAccess : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "UserPropertyAccess",
            columns: table => new
            {
                UserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                PropertyId = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserPropertyAccess", x => new { x.UserId, x.PropertyId });
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(name: "UserPropertyAccess");
}
