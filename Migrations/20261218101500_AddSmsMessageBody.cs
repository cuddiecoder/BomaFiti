using BomaFiti.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations;

[DbContext(typeof(BomaPlatformDbContext))]
[Migration("20261218101500_AddSmsMessageBody")]
public sealed class AddSmsMessageBody : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(
            name: "MessageBody",
            table: "SmsMessages",
            type: "character varying(2000)",
            maxLength: 2000,
            nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "MessageBody", table: "SmsMessages");
}
