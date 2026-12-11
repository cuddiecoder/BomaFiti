using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations.ShopDb
{
    /// <inheritdoc />
    public partial class AddOrderCancellation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CancellationReason",
                table: "ShopOrders",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CancelledAtUtc",
                table: "ShopOrders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancelledByUserId",
                table: "ShopOrders",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SupersededByOrderId",
                table: "ShopOrders",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SupersedesOrderId",
                table: "ShopOrders",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShopOrders_SupersededByOrderId",
                table: "ShopOrders",
                column: "SupersededByOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_ShopOrders_SupersedesOrderId",
                table: "ShopOrders",
                column: "SupersedesOrderId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ShopOrders_SupersededByOrderId",
                table: "ShopOrders");

            migrationBuilder.DropIndex(
                name: "IX_ShopOrders_SupersedesOrderId",
                table: "ShopOrders");

            migrationBuilder.DropColumn(
                name: "CancellationReason",
                table: "ShopOrders");

            migrationBuilder.DropColumn(
                name: "CancelledAtUtc",
                table: "ShopOrders");

            migrationBuilder.DropColumn(
                name: "CancelledByUserId",
                table: "ShopOrders");

            migrationBuilder.DropColumn(
                name: "SupersededByOrderId",
                table: "ShopOrders");

            migrationBuilder.DropColumn(
                name: "SupersedesOrderId",
                table: "ShopOrders");
        }
    }
}
