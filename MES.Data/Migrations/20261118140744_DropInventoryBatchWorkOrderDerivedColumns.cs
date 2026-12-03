using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropInventoryBatchWorkOrderDerivedColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InventoryBatch_SalesOrderNo",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "IsLinkedToWorkOrder",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "OrderItemIds",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "SalesOrderNo",
                table: "InventoryBatch");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsLinkedToWorkOrder",
                table: "InventoryBatch",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "OrderItemIds",
                table: "InventoryBatch",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SalesOrderNo",
                table: "InventoryBatch",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_InventoryBatch_SalesOrderNo",
                table: "InventoryBatch",
                column: "SalesOrderNo");
        }
    }
}
