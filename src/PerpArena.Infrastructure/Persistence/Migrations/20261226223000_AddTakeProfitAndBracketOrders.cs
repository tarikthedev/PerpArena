using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerpArena.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTakeProfitAndBracketOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_orders_stop_requires_stop_price",
                table: "orders");

            migrationBuilder.AddColumn<Guid>(
                name: "oco_group_id",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "parent_order_id",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "stop_loss_price",
                table: "orders",
                type: "numeric(20,8)",
                precision: 20,
                scale: 8,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "take_profit_price",
                table: "orders",
                type: "numeric(20,8)",
                precision: 20,
                scale: 8,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_orders_oco_group",
                table: "orders",
                column: "oco_group_id",
                filter: "oco_group_id IS NOT NULL AND status IN (1, 2, 3)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_stop_loss_price_positive",
                table: "orders",
                sql: "stop_loss_price IS NULL OR stop_loss_price > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_stop_requires_stop_price",
                table: "orders",
                sql: "order_type NOT IN (3, 4) OR stop_price IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_take_profit_price_positive",
                table: "orders",
                sql: "take_profit_price IS NULL OR take_profit_price > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_orders_oco_group",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_orders_stop_loss_price_positive",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_orders_stop_requires_stop_price",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_orders_take_profit_price_positive",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "oco_group_id",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "parent_order_id",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "stop_loss_price",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "take_profit_price",
                table: "orders");

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_stop_requires_stop_price",
                table: "orders",
                sql: "order_type <> 3 OR stop_price IS NOT NULL");
        }
    }
}
