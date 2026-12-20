using System;
using BomaFiti.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations;

[DbContext(typeof(BomaPlatformDbContext))]
[Migration("20261218170000_AddCompanyAccountLifecycleStatus")]
public sealed class AddCompanyAccountLifecycleStatus : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "AccountStatus", table: "Companies", type: "integer", nullable: false, defaultValue: 1);
        migrationBuilder.AddColumn<DateTime>(
            name: "AccountStatusChangedAtUtc", table: "Companies", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "AccountStatusReason", table: "Companies", type: "character varying(1000)", maxLength: 1000, nullable: true);
        migrationBuilder.Sql("UPDATE \"Companies\" SET \"AccountStatus\" = 2, \"AccountStatusReason\" = 'Previously deactivated before account status tracking.' WHERE \"IsActive\" = FALSE");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "AccountStatus", table: "Companies");
        migrationBuilder.DropColumn(name: "AccountStatusChangedAtUtc", table: "Companies");
        migrationBuilder.DropColumn(name: "AccountStatusReason", table: "Companies");
    }

    protected override void BuildTargetModel(Microsoft.EntityFrameworkCore.ModelBuilder modelBuilder)
        => new BomaPlatformDbContextModelSnapshot().BuildTargetModelForMigration(modelBuilder);
}
