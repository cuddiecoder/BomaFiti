using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BomaFiti.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlatformSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AdvantaBaseUrl = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    AdvantaApiKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    AdvantaPartnerId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    AdvantaSenderId = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    CostRatePerUnit = table.Column<decimal>(type: "numeric", nullable: false),
                    ParentBalance = table.Column<decimal>(type: "numeric", nullable: true),
                    ParentBalanceCheckedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformSettings", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlatformSettings");
        }
    }
}
