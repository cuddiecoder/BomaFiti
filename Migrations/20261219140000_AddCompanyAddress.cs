using BomaFiti.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations;

[DbContext(typeof(BomaPlatformDbContext))]
[Migration("20261219140000_AddCompanyAddress")]
public sealed class AddCompanyAddress : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Address",
            table: "Companies",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "Address", table: "Companies");
    }

    protected override void BuildTargetModel(Microsoft.EntityFrameworkCore.ModelBuilder modelBuilder)
        => new BomaPlatformDbContextModelSnapshot().BuildTargetModelForMigration(modelBuilder);
}
